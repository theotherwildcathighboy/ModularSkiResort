// Poster.cs - T346 "Save as picture" in the host: the game's font files read and drawn by PosterText (the code the game's export job
// runs), the poster rules (PosterRules) and the poster / no-label renders of a scene (docs research 1.1 T346-REPORT).
// The fonts are the game's own files (Content/Game/UI/Fonts in the install); the host finds the install through CS2_GAME_DIR or the
// default Steam folder. Without the game the font checks print one SKIP line (CI has no game; the mod compile needs it anyway).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static partial class Poster
    {
        /// <summary>The game's UI font folder, null when no install is found.</summary>
        public static string FontDir()
        {
            string env = Environment.GetEnvironmentVariable("CS2_GAME_DIR");
            var tries = new List<string>();
            if (!string.IsNullOrEmpty(env))
                tries.Add(env);
            tries.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II");
            foreach (string t in tries)
            {
                string dir = Path.Combine(t, PosterRules.FontFolder.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(Path.Combine(dir, PosterRules.FontFiles[0])))
                    return dir;
            }
            return null;
        }

        /// <summary>T352d: the hand face the host draws with (the PT_HAND_FONT file, a candidate's .ttf), "" = option C. The mod's own
        /// switch is PosterRules.HandFontFile; the host reads a candidate from anywhere so it can be judged before it is bundled. T353c: without
        /// PT_HAND_FONT the host draws the bundled face (mod/SkiResortMod/Fonts/HandFontFile, as the game does); PT_HAND_FONT=none draws option C.</summary>
        public static string HandFontPath()
        {
            string env = Environment.GetEnvironmentVariable("PT_HAND_FONT");
            if (env == "none")
                return "";
            if (!string.IsNullOrEmpty(env))
                return env;
            string bundled = Path.Combine("mod", "SkiResortMod", PosterRules.HandFontFolder, PosterRules.HandFontFile);
            return !string.IsNullOrEmpty(PosterRules.HandFontFile) && File.Exists(bundled) ? bundled : "";
        }

        /// <summary>The four face files in one buffer (PosterRules.FontFiles order) and their faces; T352d: the hand face (HandFontPath) as the
        /// fifth when it opens.</summary>
        public static bool LoadFonts(string dir, out HItems<byte> data, out PosterFaces faces, string script = null)
        {
            script = script ?? ScriptFile;
            data = HItems<byte>.New();
            var bases = new int[PosterRules.FontFiles.Length + 2];
            string hand = HandFontPath();
            for (int i = 0; i < bases.Length; i++)
            {
                string path = i < PosterRules.FontFiles.Length ? Path.Combine(dir, PosterRules.FontFiles[i]) : i == PosterRules.FontFiles.Length ? hand : script == "" ? "" : Path.Combine(dir, script);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    bases[i] = -1;
                    continue;
                }
                bases[i] = data.Count;
                byte[] b = File.ReadAllBytes(path);
                data.G.Ensure(data.Count + b.Length);
                Array.Copy(b, 0, data.G.A, data.Count, b.Length);
                data.G.N += b.Length;
            }
            faces = new PosterFaces
            {
                Regular = PosterText.Open(ref data, bases[0]),
                Bold = PosterText.Open(ref data, bases[1]),
                RegularFallback = PosterText.Open(ref data, bases[2]),
                BoldFallback = PosterText.Open(ref data, bases[3]),
                Hand = PosterText.Open(ref data, bases[4]),
                Script = PosterText.Open(ref data, bases[5]),
            };
            if (faces.Hand.Ok == 0)
                bases[4] = -1;
            s_Bases = bases;
            return faces.Regular.Ok != 0 && faces.Bold.Ok != 0;
        }

        public static HItems<int> Cps(string s)
        {
            var c = HItems<int>.New();
            PosterRules.CodePoints(s, ref c);
            return c;
        }

        /// <summary>One label drawn the export's way: the text's outline into a local bitmap, its halo, the blit (turned).</summary>
        public static void DrawLabel(ref HItems<uint> canvas, int cw, int ch, ref HItems<byte> font, in PosterFaces faces, string text, int weight, float px,
            float2 center, float angle, float3 ink, float3 halo, float haloPx, ref HFloats segs, ref HFloats pts, ref HFloats cov, ref HFloats hal)
        {
            HItems<int> cps = Cps(text);
            float w = PosterText.Measure(ref font, faces, weight, ref cps, 0, cps.Count, px, 0f, out _);
            float2 ext = PosterText.Extent(faces, weight, px);
            int pad = (int)math.ceil(haloPx) + 2;
            int lw = (int)math.ceil(w) + 2 * pad, lh = (int)math.ceil(ext.x + ext.y) + 2 * pad;
            segs.Clear();
            PosterText.TextSegs(ref font, faces, weight, ref cps, 0, cps.Count, px, 0f, new float2(pad, pad + ext.x), ref segs, ref pts);
            PosterText.Fill(ref segs, ref cov, lw, lh);
            PosterText.Halo(ref cov, ref hal, lw, lh, haloPx);
            PosterText.Blit(ref canvas, cw, ch, ref cov, ref hal, lw, lh, center, angle, ink, halo, haloPx > 0f ? 0.92f : 0f);
        }

        public static byte[] Rgb(HItems<uint> canvas, int n)
        {
            var rgb = new byte[n * 3];
            for (int i = 0; i < n; i++)
            {
                uint c = canvas.Get(i);
                rgb[3 * i] = (byte)(c & 0xFF);
                rgb[3 * i + 1] = (byte)((c >> 8) & 0xFF);
                rgb[3 * i + 2] = (byte)((c >> 16) & 0xFF);
            }
            return rgb;
        }

        // ---- the poster in the host --------------------------------------------------------------------------------------------------------

        /// <summary>T352f step 1: the game's view azimuth, the port's own scan (PanoramaWork.ScanAzimuth, run as the frame step runs it: after
        /// Prepare, ScanSteps views at ScanPx). Cached per scene object (the scene is smoothed once before the paints).</summary>
        public static float GameAzimuth(Scene s)
        {
            double key = 0;
            foreach (TrailIn t in s.Trails)
                foreach (float2 q in t.Pts)
                    key = key * 1.000001 + q.x * 0.37 + q.y;   // the smoothing moves the points: a smoothed scene scans again
            lock (s_Az)
                if (s_Az.TryGetValue(s, out object hit) && ((double[])hit)[0] == key)
                    return (float)((double[])hit)[1];
            var wk = Parity.Work(s);
            var st = new PanoramaState { Framing = Renderer.Framing, Style = Renderer.Look, AzAuto = 1, Width = PanoramaPasses.ScanPx, Height = PanoramaPasses.ScanPx };
            wk.Prepare(ref st);
            wk.ScanAzimuth(ref st);
            float az = st.AzDeg;
            lock (s_Az)
            {
                s_Az.Remove(s);
                s_Az.Add(s, new[] { key, az });
            }
            return az;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Scene, object> s_Az = new System.Runtime.CompilerServices.ConditionalWeakTable<Scene, object>();

        /// <summary>The 1.1 P1 rule the scan replaced (PanoramaSystem.ViewAzimuth before T352f): the sum of the lifts' unit directions base to
        /// top, snapped to 15 degrees. Kept for the PB-az report (the cancel case: lifts on two sides of a ridge).</summary>
        public static float LiftAzimuth(Scene s)
        {
            float2 up = float2.zero;
            foreach (LiftIn l in s.Lifts)
                up += math.normalizesafe(l.Top - l.Base);
            if (math.lengthsq(up) < 1e-6f)
                return 0f;
            float az = math.round(math.degrees(math.atan2(up.x, up.y)) / 15f) * 15f;
            return (az % 360f + 360f) % 360f;
        }

        /// <summary>r12: the scene being rendered reads its heights in feet (Scene.Imperial; the game's DisplayUnits.HeightText).</summary>
        [ThreadStatic] private static bool s_Imperial;

        private static string Height(float m) => s_Imperial ? $"{Math.Round(m * 3.28084f) + 0.0:#,0} ft" : $"{Math.Round(m) + 0.0:#,0} m";   // + 0.0: no "-0 m"

        /// <summary>The lift type words of LocaleEN SkiResort.Hub.LIFT_TYPE[*] (the hub's names; the host has no localization manager).</summary>
        private static readonly Dictionary<string, string> TypeWords = new Dictionary<string, string>
        {
            { "fixedGrip", "Fixed-grip" }, { "detachable", "Detachable" }, { "gondola", "Gondola" }, { "tram", "Tram" },
        };

        /// <summary>T352a host stand-ins for what the game reads from the catalog (SkiCatalog SeatsPerCarrier and SpeedMps by type).</summary>
        private static readonly Dictionary<string, (int Seats, float Speed)> TypeSeats = new Dictionary<string, (int, float)>
        {
            { "fixedGrip", (3, 2.2f) }, { "detachable", (4, 5f) }, { "gondola", (8, 5.5f) }, { "tram", (100, 10f) },
        };

        /// <summary>T352a: a lift's capacity per hour in a scene: the area's capacity (extras.json) shared by seats x speed / length, so the
        /// rows sum to the area's figure as the game's do. -1 = the scene has no capacity (a dash).</summary>
        public static float[] LiftCapacities(Scene s)
        {
            var cap = new float[s.Lifts.Count];
            float sum = 0f;
            for (int i = 0; i < cap.Length; i++)
            {
                LiftIn l = s.Lifts[i];
                (int seats, float speed) = l.Type != null && TypeSeats.TryGetValue(l.Type, out var t) ? t : (0, 0f);
                cap[i] = seats > 0 ? seats * speed / math.max(1f, math.distance(l.Base, l.Top)) : -1f;
                sum += math.max(0f, cap[i]);
            }
            for (int i = 0; i < cap.Length; i++)
                cap[i] = s.CapacityPerHour >= 0f && cap[i] >= 0f && sum > 0f ? s.CapacityPerHour * cap[i] / sum : -1f;
            return cap;
        }

        /// <summary>The band's facts from a scene, as the hub fills them in game: the lift types, the area's capacity and snowmaking from
        /// extras.json (the game's "no value" dash when the scene has none).</summary>
        public static PosterRules.Facts FactsOf(Scene s, Field f, out float summit, out float base_)
        {
            var fx = new PosterRules.Facts { Area = s.Title ?? s.Name, Season = PosterRules.SeasonText("Winter {YEARS}", 2031, 7, 0.917f, 1.17f) };
            summit = float.MinValue;
            base_ = float.MaxValue;
            float longest = -1f;
            var counts = new int[5];
            foreach (TrailIn t in s.Trails)
            {
                float len = 0f;
                for (int i = 0; i + 1 < t.Pts.Length; i++)
                    len += math.distance(t.Pts[i], t.Pts[i + 1]);
                longest = math.max(longest, len);
                counts[math.clamp(t.Band, 0, 4)]++;
                foreach (float2 p in t.Pts)
                {
                    float h = f.Height(p.x, p.y);
                    summit = math.max(summit, h);
                    base_ = math.min(base_, h);
                }
            }
            float[] caps = LiftCapacities(s);
            int liftNo = 0;
            foreach (LiftIn l in s.Lifts)
            {
                float hb = f.Height(l.Base.x, l.Base.y), ht = f.Height(l.Top.x, l.Top.y);
                summit = math.max(summit, math.max(hb, ht));
                base_ = math.min(base_, math.min(hb, ht));
                float len = math.length(new float3(l.Top.x - l.Base.x, ht - hb, l.Top.y - l.Base.y));
                fx.Lifts.Add(new PosterRules.LiftRow { Name = l.Name ?? "", Type = l.Type != null && TypeWords.TryGetValue(l.Type, out string tw) ? (TypeSeats.TryGetValue(l.Type, out var ts) ? PosterRules.TypeText("{SEATS}-seat {TYPE}", tw, ts.Seats) : tw) : "–", Length = LengthText(len), Ride = $"{Math.Max(1, Math.Round(len / 5f / 60f))} min",
                    Capacity = PosterRules.CapacityText("{CAP}/h", caps[liftNo++], CultureInfo.InvariantCulture, "–") });
            }
            string[] values = { Height(summit), Height(base_), Height(summit - base_), LengthText(longest),
                s.Trails.Count.ToString(), s.Lifts.Count.ToString(),
                s.CapacityPerHour >= 0f ? $"{Math.Round(s.CapacityPerHour):#,0}/h" : "–", s.SnowmakingPct >= 0f ? $"{Math.Round(s.SnowmakingPct):0}%" : "–" };
            string[] labels = { "Summit", "Base", "Vertical", "Longest trail", "Trails", "Lifts", "Uphill capacity", "Snowmaking" };
            for (int i = 0; i < 8; i++)
            {
                fx.StatValue[i] = values[i];
                fx.StatLabel[i] = labels[i];
            }
            float3[] colors = { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Black, PosterRules.DoubleBlack };
            for (int b = 0; b < 5; b++)
                if (counts[b] > 0)
                {
                    fx.ShareCounts.Add(counts[b]);
                    fx.ShareColors.Add(colors[b]);
                }
            string[] words = { "Easy", "More difficult", "Most difficult", "Experts only" };
            bool[] naShown = PosterRules.NaBandsShown(true, counts[1], counts[2], counts[3], counts[4]);   // r13 batch 4: the hub's key rule
            for (int b = 1; b <= 4; b++)
                if (naShown[b])
                    fx.Key.Add(new PosterRules.KeyRow { Shape = PosterRules.MarkShape(b, 0, false), Color = PosterRules.MarkColor(b, 0, false), Word = words[b - 1] });
            if (s.Services.Count > 0)
                fx.Services.AddRange(s.Services);
            else
                fx.Services.Add("Lodges: 2");
            // T353c: the place glyphs the key names and the lot spaces, from the scene's world places (T353b, extras.json places[]: the hub's
            // PlaceKeyFacts over the same records)
            var recs = new PlaceFloats { L = s.Places };
            fx.PictoMask = Pictos.KeyMask(ref recs);
            int lotSpaces = 0;
            for (int at = 0; at + PanoramaPlaces.PlaceStride <= s.Places.Count; at += PanoramaPlaces.PlaceStride)
                if ((int)s.Places[at] == PanoramaPlaces.KindParking)
                    lotSpaces += (int)s.Places[at + 4];
            string[] pw = { "Tickets", "Food", "Ski school", "First aid", "Restrooms", "Lodging", "Medical", "Bus", "Train", "Parking", "Paid parking" };
            for (int id = 0; id < Pictos.Count; id++)
                fx.PictoWords[id] = pw[id];
            if (lotSpaces > 0)
                fx.Services.Add($"Parking: {lotSpaces:#,0} spaces");
            return fx;
        }

        public sealed class Result
        {
            public int W, H, PaintH, BandH, Placed, Dropped, Missing;
            /// <summary>T352d: road names and highway tags placed and dropped; the hand face drew them; the lettering pass (PathPoint).</summary>
            public int RoadsPlaced, RoadsDropped;
            public bool Hand;
            public PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>> Work;
            public double MainMs;
            public double PaintMs, LetterMs, PngMs, FilterMs, SetupMs;
            public string Written;
            public byte[] Rgb, RefPng;
            public long PaintBytes;
            public HFloats Placements, Lines, Spots;
            /// <summary>T352e: the cartouche's box (when placed), the skyline bins it was judged on, and the compass box.</summary>
            public float4 Cartouche, Compass;
            public bool CartouchePlaced;
            public float[] Horizon, Resort;
            public string Path;
            /// <summary>T352f: the painted view's azimuth, the hidden set (back flag, hidden share, low trails, OvHidden), the plates (placed,
            /// last resort, legend rows, numbered trails lost) and the inset (when drawn).</summary>
            public float AzDeg, HiddenShare;
            public int Back, LowTrails, Discs, Forced, LegendRows, Lost;
            public float[] Hidden;
            public InsetResult Inset;
        }

        /// <summary>T352f step 3: the inset of a rendered poster: its box, the back scene, its view and how much of the back set it shows, its
        /// lettering's counts, its painting's time and working memory (the game paints it after the main painting's buffers went back).</summary>
        public sealed class InsetResult
        {
            public PosterRules.InsetLayout Lay;
            public Scene Scene;
            public float AzDeg, HiddenShare;
            public int Trails, Lifts, Placed, Dropped, Discs, Lost;
            public string Heading;
            public double Ms;
            public long PaintBytes;
            public float2 ArrowFrom;
            /// <summary>Fix round: the inset's own hidden set and the names its lettering placed (trails, lifts).</summary>
            public float[] Hidden;
            public readonly List<string> TrailNames = new List<string>(), LiftNames = new List<string>();
        }

        /// <summary>T352f: the last "poster" case ExportTests rendered (BackGate PB-back).</summary>
        public static Result LastPoster;

        /// <summary>Numbers on the pictures at all (PT_NUMBERS=0: none, Options "Trail numbers" off); NumberText reads each trail's own.</summary>
        public static bool NumbersOn => Environment.GetEnvironmentVariable("PT_NUMBERS") != "0";

        /// <summary>T352f step 3: the inset (the game's StepInset, InsetLetters and InsetPicture): the back set's scene (OvHidden of the main
        /// painting), painted at the inset's picture size with its own scan (NaN azimuth), lettered with the main picture's type sizes, numbers
        /// and marks, copied into the canvas at its box. Null when the back set has no trail.</summary>
        private static InsetResult PaintInset(Scene scene, float[] hid, PosterRules.InsetLayout lay, HItems<byte> font, int[] bases, PosterRules.Lettering lt, bool eu,
            HItems<uint> canvas, int canvasW)
        {
            var bt = new bool[scene.Trails.Count];
            var bl = new bool[scene.Lifts.Count];
            for (int t = 0; t < bt.Length; t++)
                bt[t] = PanoramaPasses.BackTrail(hid, t);
            for (int l = 0; l < bl.Length; l++)
                bl[l] = PanoramaPasses.BackLift(hid, l);
            var map = new List<int>();
            Scene sub = scene.Subset(bt, bl, map);
            if (sub.Trails.Count == 0)
                return null;
            var res = new InsetResult { Lay = lay, Scene = sub, Trails = sub.Trails.Count, Lifts = sub.Lifts.Count };
            var sw = Stopwatch.StartNew();
            InkGate.ApplyScheme(sub, eu);
            var wk = Parity.Work(sub);
            PanoramaState st = Parity.Run(ref wk, float.NaN, lay.PicW, lay.PicH);
            res.Ms = sw.Elapsed.TotalMilliseconds;
            res.PaintBytes = WorkBytes(wk) + ((long)wk.F.M.G.A.Length + wk.F.B.G.A.Length + wk.F.WM.G.A.Length + wk.F.WB.G.A.Length + wk.F.WS.G.A.Length) * 4;
            res.AzDeg = st.AzDeg;
            res.HiddenShare = st.HiddenShare;
            var ic = HItems<uint>.New();
            ic.Resize(lay.PicW * lay.PicH);
            for (int i = 0; i < lay.PicW * lay.PicH; i++)
                ic.Set(i, TrailMapRules.PackRgba(wk.Img.Get(i)));
            // fix round (M1, M2): the inset names only what its own view shows (PanoramaSystem.Export InsetLetters)
            float[] ih = Arr(wk.OvHidden);
            res.Hidden = ih;
            var strings = new List<string>();
            for (int i = 0; i < sub.Trails.Count; i++)
                strings.Add(PosterRules.InsetNamesTrail(ih, i) ? TrailText(sub, i) : "");
            int liftSlot = strings.Count;
            for (int l = 0; l < sub.Lifts.Count; l++)
                strings.Add(PosterRules.InsetNamesLift(ih, l) ? sub.Lifts[l].Name ?? "" : "");
            int numSlot = strings.Count;
            for (int i = 0; i < sub.Trails.Count; i++)
                strings.Add(PosterRules.InsetNamesTrail(ih, i) ? NumberText(sub, i) : "");
            int empty = PosterRules.AddString(strings, "");
            var text = HItems<int>.New();
            var str = HItems<int>.New();
            foreach (string sv in strings)
            {
                str.Add(text.Count);
                PosterRules.CodePoints(sv, ref text);
                str.Add(text.Count - str.Get(str.Count - 1));
            }
            var marks = HFloats.New();
            foreach (TrailIn t in sub.Trails)
            {
                int cls = (int)DisplayUnits.EuClassOf(t.Band, t.GradePct);
                float3 c = PosterRules.MarkColor(t.Band, cls, eu);
                marks.Add(PosterRules.MarkShape(t.Band, cls, eu));
                marks.Add(c.x);
                marks.Add(c.y);
                marks.Add(c.z);
            }
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var pw = new PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>
            {
                Places = HFloats.New(), Glyphs = glyphs, Rows = HFloats.New(), RowScratch = HFloats.New(),
                Font = font, FontBase0 = bases[0], FontBase1 = bases[1], FontBase2 = bases[2], FontBase3 = bases[3], FontBase4 = -1, RoadSlot = empty,
                Text = text, Str = str, Cmd = HFloats.New(), Marks = marks, Reserved = HFloats.New(), Lines = wk.OvLines, Spots = HFloats.New(),
                Segs = HFloats.New(), Pts = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(), Discs = HFloats.New(), LiftSegs = HFloats.New(),
                Placed = HFloats.New(), Order = HFloats.New(), Wins = HFloats.New(), Canvas = ic, Out = HItems<int>.New(),
                W = lay.PicW, H = lay.PicH, PaintH = lay.PicH, Labels = 1, TrailSlot = 0, LiftSlot = liftSlot,
                SummitSlot = empty, BaseSlot = empty, PeakSlot = empty, LowSlot = empty, L = lt, NumSlot = numSlot, Numbers = sub.Trails.Count,
            };
            pw.Run();
            res.Placed = pw.Out.Get(0);
            res.Dropped = pw.Out.Get(1);
            res.Discs = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutDiscs);
            res.Lost = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutLost);
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            for (int k = 0; k + S - 1 < pw.Placed.Count; k += S)
            {
                int kind = (int)pw.Placed.Get(k), idx = (int)pw.Placed.Get(k + 1);
                if (kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindLift)
                    res.LiftNames.Add(sub.Lifts[idx].Name);
                else if (kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrail
                         || kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrailPath)
                    res.TrailNames.Add(sub.Trails[idx].Name);
            }
            int x0 = (int)lay.PicX, y0 = (int)lay.PicY;
            for (int y = 0; y < lay.PicH; y++)
                for (int x = 0; x < lay.PicW; x++)
                    canvas.Set((y0 + y) * canvasW + x0 + x, ic.Get(y * lay.PicW + x));
            return res;
        }

        public static string NumberText(Scene s, int i)
        {
            TrailIn t = s.Trails[i];
            if (!NumbersOn || string.IsNullOrEmpty(t.Name) || t.Number == 0)
                return "";
            return (t.Number > 0 ? t.Number : i + 1).ToString(CultureInfo.InvariantCulture);
        }

        public static string TrailText(Scene s, int i)
        {
            string n = NumberText(s, i);
            return n.Length > 0 ? n + " " + s.Trails[i].Name : s.Trails[i].Name ?? "";
        }

        /// <summary>LocaleEN SkiResort.Hub.TRAIL_MAP_SIDE[*] (the host has no localization manager).</summary>
        public static readonly string[] SideNames = { "North side", "Northeast side", "East side", "Southeast side", "South side", "Southwest side", "West side", "Northwest side" };

        internal static long WorkBytes(object wk)
        {
            long bytes = 0;
            foreach (var fld in wk.GetType().GetFields())
            {
                object v = fld.GetValue(wk);
                object g = v?.GetType().GetField("G")?.GetValue(v);
                if (g == null)
                    continue;
                Array a = (Array)g.GetType().GetField("A").GetValue(g);
                bytes += (long)a.Length * System.Runtime.InteropServices.Marshal.SizeOf(a.GetType().GetElementType());
            }
            return bytes;
        }

        public static float[] Arr(HFloats f)
        {
            var a = new float[f.Count];
            for (int i = 0; i < a.Length; i++)
                a[i] = f.Get(i);
            return a;
        }

        /// <summary>T352e: the skyline bins of a run (the game reads them from the Skyline pass's row before the buffer is released).</summary>
        public static float[] ResortOf(PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            PanoramaState st, PosterRules.Size size) => PosterRules.ResortBins(Arr(wk.Sky), size.W, size.PaintH, i => wk.Depth.Get(i), st.V.DB + PanoramaRules.KeepM);

        public static float[] HorizonOf(PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            PanoramaState st, PosterRules.Size size) => PosterRules.HorizonBins(Arr(wk.Sky), size.W, size.PaintH, st.SynthRidge != 0, i => wk.Depth.Get(i), st.V.DB + PanoramaRules.KeepM);

        /// <summary>Renders a scene's picture the export's way: the shared pass port at the picture's painting size, the canvas, the names
        /// and commands (PosterPaint over the game's fonts), the PNG.</summary>
        public static Result Render(Scene scene, HItems<byte> font, int choice, bool labels, int screenW, int screenH, string outPath, bool eu = false)
        {
            if (Environment.GetEnvironmentVariable("PT_EMBLEM") == "0")
                PosterRules.EmblemStyle = 0;   // T352e review: the solid emblem (the default is the line drawing)
            var r = new Result();
            s_Imperial = scene.Imperial;
            PosterRules.Facts fx = choice == PosterRules.SizePoster && labels ? FactsOf(scene, Field.Of(scene.Main, scene.Back), out _, out _) : null;
            PosterRules.Size size = PosterRules.SizeOf(choice, screenW, screenH, labels, fx != null ? PosterRules.BandHeight(fx) : PosterRules.PosterBandH);
            r.BandH = size.H - size.PaintH;
            r.W = size.W;
            r.H = size.H;
            r.PaintH = size.PaintH;
            var sw = Stopwatch.StartNew();
            // T352c: the lines' inks in the scheme of the marks (the hub's TrailMarkAndInk), restored after the work list is built
            var inks = new int[scene.Trails.Count];
            for (int i = 0; i < inks.Length; i++)
                inks[i] = scene.Trails[i].Ink;
            InkGate.ApplyScheme(scene, eu);
            var wk = Parity.Work(scene);
            for (int i = 0; i < inks.Length; i++)
                scene.Trails[i].Ink = inks[i];
            float az = GameAzimuth(scene);
            // T353a: the game path (AreaGiven): the hub's summit, the base area, the lowest-point mark and the secondary peaks from the scene
            AreaPoints ap = AreaPoints.Of(scene);
            PanoramaState st = Parity.Run(ref wk, az, size.W, size.PaintH, 1, ap.Summit, ap.Base, ap.Low, ap.PeakA, ap.PeakB);
            r.PaintMs = sw.Elapsed.TotalMilliseconds;
            // the working memory of the painting: every buffer's backing store
            long bytes = 0;
            foreach (var fld in wk.GetType().GetFields())
            {
                object v = fld.GetValue(wk);
                object g = v?.GetType().GetField("G")?.GetValue(v);
                if (g == null)
                    continue;
                Array a = (Array)g.GetType().GetField("A").GetValue(g);
                bytes += (long)a.Length * System.Runtime.InteropServices.Marshal.SizeOf(a.GetType().GetElementType());
            }
            bytes += ((long)wk.F.M.G.A.Length + wk.F.B.G.A.Length + wk.F.WM.G.A.Length + wk.F.WB.G.A.Length + wk.F.WS.G.A.Length) * 4;
            r.PaintBytes = bytes;
            var canvas = HItems<uint>.New();
            canvas.Resize(size.W * size.H);
            for (int i = 0; i < size.W * size.PaintH; i++)
                canvas.Set(i, TrailMapRules.PackRgba(wk.Img.Get(i)));
            for (int i = size.W * size.PaintH; i < size.W * size.H; i++)
                canvas.Set(i, TrailMapRules.PackRgba(PosterRules.Paper));

            sw.Restart();
            var strings = new List<string>();
            var cmd = new List<float>();
            var reserved = new List<float>();
            PosterRules.Lettering lt = PosterRules.LetteringOf(size.PaintH);
            int trailSlot = strings.Count;
            for (int i = 0; i < scene.Trails.Count; i++)
                strings.Add(TrailText(scene, i));   // T352f step 4: "12 Name" while numbered (PanoramaSystem.Export TrailText)
            int liftSlot = strings.Count;
            foreach (LiftIn l in scene.Lifts)
                strings.Add(l.Name ?? "");
            int numSlot = strings.Count;
            for (int i = 0; i < scene.Trails.Count; i++)
                strings.Add(NumberText(scene, i));
            int bareSlot = strings.Count;   // fix round (M4): the legend's bare names (PanoramaSystem.Export StepLetter)
            foreach (TrailIn t in scene.Trails)
                strings.Add(t.Name ?? "");
            float summitM = 0f, baseM = 0f;
            var peakTexts = new List<string>();
            string lowText = "";
            for (int i = 0; i + 4 < wk.OvSpots.Count; i += 5)
            {
                int sk = (int)wk.OvSpots.Get(i);
                if (wk.OvSpots.Get(i + 4) < 0.5f && sk > 1) continue;
                if (sk == PanoramaPasses.SpotSummit) summitM = wk.OvSpots.Get(i + 3);
                else if (sk == PanoramaPasses.SpotBase) baseM = wk.OvSpots.Get(i + 3);
                else if (sk == PanoramaPasses.SpotPeak && peakTexts.Count < PanoramaPasses.PeakSlots) peakTexts.Add(Height(wk.OvSpots.Get(i + 3)));
                else if (sk == PanoramaPasses.SpotLow) lowText = Height(wk.OvSpots.Get(i + 3));
            }
            int summitSlot = PosterRules.AddString(strings, $"Summit {Height(summitM)}"), baseSlot = PosterRules.AddString(strings, $"Base {Height(baseM)}");
            int peakSlot = strings.Count;
            for (int i = 0; i < PanoramaPasses.PeakSlots; i++)
                PosterRules.AddString(strings, i < peakTexts.Count ? peakTexts[i] : "");
            int lowSlot = PosterRules.AddString(strings, lowText);
            // T352d: the road names by name index (capitals for option C), as PanoramaSystem.Export StepLetter
            int[] bases = FontBases();
            bool hand = bases.Length > 4 && bases[4] >= 0;
            int roadSlot = strings.Count;
            foreach (string rn in scene.RoadNames)
                strings.Add(PosterRules.RoadText(rn, hand));
            var marks = HFloats.New();
            foreach (TrailIn t in scene.Trails)
            {
                int cls = (int)DisplayUnits.EuClassOf(t.Band, t.GradePct);   // T352c: the hub's class (TrailMarkAndInk), not the band
                int shape = PosterRules.MarkShape(t.Band, cls, eu);
                float3 c = PosterRules.MarkColor(t.Band, cls, eu);
                marks.Add(shape);
                marks.Add(c.x);
                marks.Add(c.y);
                marks.Add(c.z);
            }
            float4 cbox = default, comp = default;
            bool cart = false;
            float[] horizon = HorizonOf(wk, st, size), resort = ResortOf(wk, st, size);
            if (Environment.GetEnvironmentVariable("PT_NOCART") == "1")
                Array.Clear(horizon, 0, horizon.Length);   // T352e review: force the band-title fallback for a render
            var mainSw = Stopwatch.StartNew();   // T352e review: the game builds only this on the main thread (the horizon bins come from the paint thread)
            if (labels)
            {
                comp = PosterRules.Compass(cmd, strings, "N", size.W, st.V.AzDeg, lt.CompassPx);
                reserved.Add(comp.x); reserved.Add(comp.y); reserved.Add(comp.z); reserved.Add(comp.w);
                if (!size.Band)
                {
                    float4 plate = PosterRules.TitlePlate(cmd, strings, scene.Title ?? scene.Name, "Trail map", size.PaintH, size.W * 0.4f, 4);
                    reserved.Add(plate.x); reserved.Add(plate.y); reserved.Add(plate.z); reserved.Add(plate.w);
                }
                else
                {
                    // the summit and base the painting marks (the game reads both from the trail map's heights)
                    fx.StatValue[0] = Height(summitM);
                    fx.Stars = 4;
                    fx.StatValue[1] = Height(baseM);
                    // T352e: the title cartouche in the free sky corner, the band, the neatline
                    cart = PosterRules.Cartouche(cmd, strings, !string.IsNullOrEmpty(fx.Area) ? fx.Area : "Ski area", "Trail map", fx.Season, size.W, size.PaintH, horizon, resort,
                        Arr(wk.OvLines), Arr(wk.OvSpots), comp, out cbox, 4);
                    if (cart)
                    {
                        reserved.Add(cbox.x); reserved.Add(cbox.y); reserved.Add(cbox.z); reserved.Add(cbox.w);
                    }
                    // T352f step 3: the back side inset (PanoramaSystem.Export InsetPlan, StepInset, InsetLetters, InsetPicture)
                    float[] hid = Arr(wk.OvHidden);
                    if (st.Back != 0 && Environment.GetEnvironmentVariable("PT_INSET") != "0"
                        && PosterRules.InsetPlace(size.W, size.PaintH, comp, cart, cbox, Arr(wk.OvLines), Arr(wk.OvSpots), out PosterRules.InsetLayout lay))
                    {
                        r.Inset = PaintInset(scene, hid, lay, font, bases, lt, eu, canvas, size.W);
                        if (r.Inset != null)
                        {
                            reserved.Add(lay.X); reserved.Add(lay.Y); reserved.Add(lay.W); reserved.Add(lay.H);
                            float2 from = hid[3] >= 0f ? new float2(hid[3] * size.W / TrailMapRules.MapUnits, hid[4] * size.PaintH / TrailMapRules.MapUnits) : new float2(-1f);
                            r.Inset.ArrowFrom = from;
                            r.Inset.Heading = SideNames[PosterRules.SideIndex(r.Inset.AzDeg)];
                            PosterRules.DrawInset(cmd, strings, lay, r.Inset.Heading, from);
                            PosterRules.ReserveArrow(reserved, lay, from);   // fix round (M7)
                            // fix round (M9): a numbered back-set trail keeps its plate only (the game builds its strings after the inset)
                            for (int i = 0; i < scene.Trails.Count; i++)
                                if (PosterRules.PlateOnly(true, hid, i, NumberText(scene, i)))
                                    strings[trailSlot + i] = "";
                        }
                    }
                    PosterRules.Band(fx, size, strings, cmd, cart);
                    PosterRules.Neatline(cmd, reserved, size);
                }
            }
            r.MainMs = mainSw.Elapsed.TotalMilliseconds;
            var text = HItems<int>.New();
            var str = HItems<int>.New();
            foreach (string sv in strings)
            {
                str.Add(text.Count);
                PosterRules.CodePoints(sv, ref text);
                str.Add(text.Count - str.Get(str.Count - 1));
            }
            var cmdF = HFloats.New();
            foreach (float v in cmd)
                cmdF.Add(v);
            var resF = HFloats.New();
            foreach (float v in reserved)
                resF.Add(v);
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var pw = new PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>
            {
                Places = Environment.GetEnvironmentVariable("PT_PLACES") == "0" ? HFloats.New() : wk.OvPlaces, Glyphs = glyphs,   // T353b's overlay
                Rows = HFloats.New(), RowScratch = HFloats.New(),
                Font = font, FontBase0 = bases[0], FontBase1 = bases[1], FontBase2 = bases[2], FontBase3 = bases[3], FontBase4 = hand ? bases[4] : -1, RoadSlot = roadSlot,
                Text = text, Str = str, Cmd = cmdF, Marks = marks, Reserved = resF, Lines = wk.OvLines, Spots = wk.OvSpots,
                Segs = HFloats.New(), Pts = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(), Discs = HFloats.New(), LiftSegs = HFloats.New(),
                Placed = HFloats.New(), Order = HFloats.New(), Wins = HFloats.New(), Canvas = canvas, Out = HItems<int>.New(),
                W = size.W, H = size.H, PaintH = size.PaintH, Labels = labels ? 1 : 0, TrailSlot = trailSlot, LiftSlot = liftSlot,
                SummitSlot = summitSlot, BaseSlot = baseSlot, PeakSlot = peakSlot, LowSlot = lowSlot, L = lt,
                NumSlot = numSlot, Numbers = scene.Trails.Count, BareSlot = scene.Trails.Count > 0 ? bareSlot : 0,
            };
            r.SetupMs = sw.Elapsed.TotalMilliseconds;   // r9: the game's main-thread part (strings, commands, the lists), before the lettering job
            pw.Run();
            r.LetterMs = sw.Elapsed.TotalMilliseconds;
            r.Placed = pw.Out.Get(0);
            r.Dropped = pw.Out.Get(1);
            r.Missing = pw.Out.Get(2);
            r.Placements = pw.Placed;
            r.RoadsPlaced = pw.Out.Get(4);
            r.RoadsDropped = pw.Out.Get(5);
            r.Hand = pw.Out.Get(6) != 0;
            r.Discs = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutDiscs);
            r.Forced = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutForced);
            r.LegendRows = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutLegend);
            r.Lost = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutLost);
            r.AzDeg = st.AzDeg;
            r.Back = st.Back;
            r.HiddenShare = st.HiddenShare;
            r.LowTrails = st.LowTrails;
            r.Hidden = Arr(wk.OvHidden);
            r.Work = pw;
            r.Cartouche = cart ? cbox : default;
            r.CartouchePlaced = cart;
            r.Horizon = horizon;
            r.Resort = resort;
            r.Compass = comp;
            if (Environment.GetEnvironmentVariable("PT_DEBUG_LINES") == "1")
            {
                // debug: the overlay's visible lift segments (magenta) and its trail points (cyan dots) over the picture
                for (int i = 0; i + 2 < wk.OvLines.Count; i += 3 + 3 * (int)wk.OvLines.Get(i + 2))
                    if ((int)wk.OvLines.Get(i) == PanoramaPasses.LineTrail)
                        for (int q = 0; q < (int)wk.OvLines.Get(i + 2); q++)
                        {
                            int x = (int)(wk.OvLines.Get(i + 3 + 3 * q) * size.W / TrailMapRules.MapUnits), y = (int)(wk.OvLines.Get(i + 4 + 3 * q) * size.PaintH / TrailMapRules.MapUnits);
                            for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)
                                if (x + dx >= 0 && x + dx < size.W && y + dy >= 0 && y + dy < size.PaintH) canvas.Set((y + dy) * size.W + x + dx, TrailMapRules.PackRgba(new float3(0, 255, 255)));
                        }
                foreach (float4 sg in LiftSegments(wk.OvLines, size.W, size.PaintH))
                    for (float t = 0f; t <= 1f; t += 0.002f)
                    {
                        int x = (int)math.lerp(sg.x, sg.z, t), y = (int)math.lerp(sg.y, sg.w, t);
                        for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
                            if (x + dx >= 0 && x + dx < size.W && y + dy >= 0 && y + dy < size.PaintH) canvas.Set((y + dy) * size.W + x + dx, TrailMapRules.PackRgba(new float3(255, 0, 255)));
                    }
            }
            r.Lines = wk.OvLines;
            r.Spots = wk.OvSpots;
            sw.Restart();
            // the game's writer: PosterPng's scanlines (the Burst job's code), parts of a few MB (the main thread's copies), the encode
            var raw = HItems<byte>.New();
            raw.Resize(size.H * PosterPng.RowBytes(size.W));
            for (int y = 0; y < size.H; y++)
                PosterPng.FilterRow(ref canvas, ref raw, size.W, y);
            r.FilterMs = sw.Elapsed.TotalMilliseconds;
            // r9: the streamed writer (the game reads its native buffers through one chunk); PT-13 holds it to the 1.1 writer's bytes
            byte[] chunk = new byte[PartBytes];
            var z = new MemoryStream();
            long zlen = PosterPng.Zlib(new PosterPng.ArraySource(raw.G.A, raw.Count), z, chunk);
            File.Delete(outPath);
            string dir = Path.GetDirectoryName(outPath), file = Path.GetFileName(outPath);
            r.Written = PosterPng.Write(dir, n => n == 1 ? file : file.Replace(".png", $" ({n}).png"),
                st2 => PosterPng.Png(st2, size.W, size.H, new PosterPng.ArraySource(z.GetBuffer(), zlen), chunk));
            r.RefPng = ExportBench.RefEncode(raw.G.A, raw.Count, size.W, size.H, PartBytes);
            r.Rgb = Rgb(canvas, size.W * size.H);
            r.PngMs = sw.Elapsed.TotalMilliseconds;
            r.Path = outPath;
            return r;
        }

        /// <summary>The deflate input chunk (PanoramaSystem.Export ExportPartBytes).</summary>
        private const int PartBytes = 2 << 20;

        private static int[] s_Bases;
        /// <summary>The Chinese, Japanese or Korean face of the pictures (PosterRules.ScriptFont), "" = none.</summary>
        public static string ScriptFile = "";

        /// <summary>PT-cart: the placed cartouche's own checks (sky under it, off the compass, the names, the lines and the spots).</summary>
        private static void CartPlaced(string tag, Result r, Action<bool, string, string> check)
        {
            float4 b = r.Cartouche;
            PosterRules.Lettering lt = PosterRules.LetteringOf(r.PaintH);
            bool inside = b.x >= 0f && b.y >= 0f && b.x + b.z <= r.W && b.y + b.w <= r.PaintH;
            float worst = float.MaxValue;
            int n = r.Horizon.Length;
            for (int bin = (int)(b.x / r.W * n); bin <= math.min(n - 1, (int)((b.x + b.z) / r.W * n)); bin++)
                worst = math.min(worst, r.Horizon[bin] - (b.y + b.w));
            check(inside && worst >= 0.02f * r.PaintH - 0.5f, "PT-cart", $"{tag}: the cartouche is inside the painting and over the sky (at least {worst:F0} px of sky under it, the skyline bins carry the far-band and synthesized-range margins)");
            float4 c = r.Compass;
            check(!(b.x < c.x + c.z && b.x + b.z > c.x && b.y < c.y + c.w && b.y + b.w > c.y), "PT-cart", $"{tag}: the cartouche does not touch the compass box");
            int hitNames = 0;
            for (int k = 0; k + 8 < r.Placements.Count; k += PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride)
            {
                float cx = r.Placements.Get(k + 2), cy = r.Placements.Get(k + 3), hw = r.Placements.Get(k + 4) * 0.5f, hh = r.Placements.Get(k + 5) * 0.5f;
                if (cx + hw > b.x && cx - hw < b.x + b.z && cy + hh > b.y && cy - hh < b.y + b.w)
                    hitNames++;
            }
            check(hitNames == 0, "PT-cart", $"{tag}: no placed name (trail, lift, elevation) overlaps the cartouche ({hitNames} of {r.Placed})");
            // every visible trail and lift point, and every visible peak or base spot, stands outside the plate
            int pts = 0;
            for (int i = 0; i + 2 < r.Lines.Count; i += 3 + 3 * (int)r.Lines.Get(i + 2))
                for (int q = 0; q < (int)r.Lines.Get(i + 2); q++)
                    if (((int)r.Lines.Get(i + 5 + 3 * q) & PanoramaPasses.FlagVisible) != 0)
                    {
                        float x = r.Lines.Get(i + 3 + 3 * q) * r.W / TrailMapRules.MapUnits, y = r.Lines.Get(i + 4 + 3 * q) * r.PaintH / TrailMapRules.MapUnits;
                        if (x >= b.x && x <= b.x + b.z && y >= b.y && y <= b.y + b.w)
                            pts++;
                    }
            int spotsIn = 0;
            for (int i = 0; i + 4 < r.Spots.Count; i += 5)
                if (r.Spots.Get(i + 4) > 0.5f)
                {
                    float x = r.Spots.Get(i + 1) * r.W / TrailMapRules.MapUnits, y = r.Spots.Get(i + 2) * r.PaintH / TrailMapRules.MapUnits;
                    if (x >= b.x - lt.SpotPx * 7f && x <= b.x + b.z + lt.SpotPx * 7f && y >= b.y - lt.SpotPx * 2.5f && y <= b.y + b.w + lt.SpotPx * 2.5f)
                        spotsIn++;
                }
            check(pts == 0 && spotsIn == 0, "PT-cart", $"{tag}: no visible trail or lift point ({pts}) and no summit / base spot or its label room ({spotsIn}) lies in the cartouche");
        }

        /// <summary>PT-cart (T352e): the title cartouche of a rendered poster sits inside the sky (clear of the skyline by a margin), clear of
        /// the compass, every placed name, every visible trail and lift segment and the elevation spots; it is reserved (no name over it); the
        /// fallback (no free sky) draws no cartouche and leaves the band's own title; PT-neat: the neatline's frames and the reserved edge strips;
        /// PT-season: the season line from the calendar numbers.</summary>
        public static void CartoucheTests(string tag, Result r, Action<bool, string, string> check, Action<string> info)
        {
            // T352f fix round: no free sky corner is no failure: the band carries the title (the fallback's own check is below); the gate
            // fails on a cartouche over ink, never on a missing corner
            if (r.CartouchePlaced)
            {
                check(true, "PT-cart", $"{tag}: a sky corner is free and the title cartouche is placed at {r.Cartouche.x:F0}, {r.Cartouche.y:F0} ({r.Cartouche.z:F0} x {r.Cartouche.w:F0} px)");
                CartPlaced(tag, r, check);
            }
            else
                info($"PT-cart {tag}: no sky corner is free: the band carries the title (the fallback)");
            // the fallback: no free sky, no cartouche, nothing drawn
            var cmd = new List<float>();
            var strs = new List<string>();
            var ground = new float[PosterRules.HorizonBinCount];
            for (int i = 0; i < ground.Length; i++)
                ground[i] = 40f;
            bool placed = PosterRules.Cartouche(cmd, strs, "Corwen", "Trail map", "Winter 2031-32", r.W, r.PaintH, ground, ground, new float[0], new float[0], r.Compass, out _);
            var cmd2 = new List<float>();
            var strs2 = new List<string>();
            var fx = new PosterRules.Facts { Area = "Corwen" };
            PosterRules.Band(fx, new PosterRules.Size { W = r.W, PaintH = r.PaintH, H = r.H }, strs2, cmd2, false);
            var cmd3 = new List<float>();
            var strs3 = new List<string>();
            PosterRules.Band(fx, new PosterRules.Size { W = r.W, PaintH = r.PaintH, H = r.H }, strs3, cmd3, true);
            check(!placed && cmd.Count == 0 && strs.Count == 0 && strs2.Contains("Corwen") && !strs3.Contains("Corwen"), "PT-cart",
                $"{tag}: with the ground reaching the top the cartouche is not drawn and the band title carries the name; with the cartouche the band does not repeat it");
            // a tall mountain in the corner column takes the corner away; a free sky takes it at the first (largest) scale
            var tall = new float[PosterRules.HorizonBinCount];
            for (int i = 0; i < tall.Length; i++)
                tall[i] = r.PaintH;
            var cmd4 = new List<float>();
            bool free = PosterRules.Cartouche(cmd4, new List<string>(), "Corwen", "Trail map", "", r.W, r.PaintH, tall, tall, new float[0], new float[0], r.Compass, out float4 fb);
            var cmd5 = new List<float>();
            var line = new float[] { 0f, 0f, 2f, 40f / 4096f * 1000f, 200f / 2138f * 1000f, 1f, 60f / 4096f * 1000f, 220f / 2138f * 1000f, 1f };
            bool blocked = PosterRules.Cartouche(cmd5, new List<string>(), "Corwen", "Trail map", "", r.W, r.PaintH, tall, tall, line, new float[0], r.Compass, out _);
            check(free && fb.z > 0f && !blocked, "PT-cart", "open sky takes the cartouche; a trail line through the corner takes it away (the fallback follows)");
            // PT-stars: a row of stars under the area's name, inside the plate; none without a star
            var cmd6 = new List<float>();
            bool starred = PosterRules.Cartouche(cmd6, new List<string>(), "Corwen", "Trail map", "", r.W, r.PaintH, tall, tall, new float[0], new float[0], r.Compass, out float4 sb, 4);
            int Tris(List<float> c, float4 inside)
            {
                int k = 0;
                for (int i = 0; i + PosterRules.Stride - 1 < c.Count; i += PosterRules.Stride)
                    if ((int)c[i] == PosterRules.OpTri && c[i + 1] > inside.x && c[i + 1] < inside.x + inside.z && c[i + 2] > inside.y && c[i + 2] < inside.y + inside.w)
                        k++;
                return k;
            }
            check(starred && Tris(cmd6, sb) == Tris(cmd4, fb) + 20 && sb.Equals(fb) && PosterRules.StarsWidth(0, 10f) == 0f && Math.Abs(PosterRules.StarsWidth(5, 10f) - 58f) < 0.01f,
                "PT-stars", "four stars are twenty triangles inside a plate of the same size");
            // PT-neat: the neatline's three frames and four reserved edge strips
            var nc = new List<float>();
            var nr = new List<float>();
            PosterRules.Neatline(nc, nr, new PosterRules.Size { W = r.W, PaintH = r.PaintH, H = r.H });
            int rects = 0;
            bool outer = false;
            for (int i = 0; i + PosterRules.Stride - 1 < nc.Count; i += PosterRules.Stride)
                if ((int)nc[i] == PosterRules.OpRect)
                {
                    rects++;
                    if (Math.Abs(nc[i + 1] - PosterRules.NeatlineOuterInset) < 0.01f && Math.Abs(nc[i + 2] - PosterRules.NeatlineOuterInset) < 0.01f && nc[i + 3] >= r.W - 12f)
                        outer = true;
                }
            check(rects == 12 && outer && nr.Count == 16 && r.W == 4096, "PT-neat", $"{tag}: the neatline is two ink frames round a pale wash ({rects} strips, the outer at {PosterRules.NeatlineOuterInset} px) and reserves its four edge strips");
            // PT-season
            string a = PosterRules.SeasonText("Winter {YEARS}", 2031, 7, 0.917f, 1.17f), s2 = PosterRules.SeasonText("Winter {YEARS}", 2031, 1, 0.42f, 0.66f),
                s3 = PosterRules.SeasonText("Winter {YEARS}", 2031, 8, 0.02f, 0.27f), s4 = PosterRules.SeasonText("Winter {YEARS}", 2099, 7, 0.917f, 1.17f), s5 = PosterRules.SeasonText("", 2031, 7, 0.9f, 1.1f);
            check(a == "Winter 2031-32" && s2 == "Winter 2031" && s3 == "Winter 2032" && s4 == "Winter 2099-00" && s5 == "", "PT-season",
                $"the season line: a winter over the new year \"{a}\", a mid-year winter \"{s2}\", a winter early in the next year \"{s3}\", the century turn \"{s4}\", no format gives an empty line");
        }

        /// <summary>T352e review: what moving the grain into the painter job saved on the main thread: the old list (one Line command per fiber)
        /// against the one command that stands now.</summary>
        public static void GrainTimeInfo(Action<string> info)
        {
            double oldMs = 1e9, newMs = 1e9;
            int n = 0;
            for (int rep = 0; rep < 5; rep++)
            {
                var sw = Stopwatch.StartNew();
                var cmd = new List<float>();
                uint seed = PosterRules.GrainSeed;
                n = PosterRules.GrainCount(0, 0, 4096, 464);
                for (int i = 0; i < n; i++)
                {
                    PosterRules.GrainFiber(ref seed, 0, 0, 4096, 464, 1f, out float2 a, out float2 b, out float w, out float3 c, out float al);
                    PosterRules.Line(cmd, a.x, a.y, b.x, b.y, w, c, al);
                }
                oldMs = Math.Min(oldMs, sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                var one = new List<float>();
                PosterRules.Grain(one, 0, 0, 4096, 464, 1f);
                newMs = Math.Min(newMs, sw.Elapsed.TotalMilliseconds);
            }
            info($"PT-grain: the grain on the main thread, best of 5: {n} Line commands {oldMs:F3} ms before, one command {newMs:F4} ms now (the painter job draws the fibers)");
        }

        /// <summary>PT-cap (T352a): the lift table's capacity column. The shown rows' capacities add up to the Uphill capacity cell within
        /// rounding (half a unit per row), a lift without a rider shows a dash, and the type text carries the seat count.</summary>
        public static void CapTests(Scene scene, Action<bool, string, string> check)
        {
            // the poster's stats and its trail table: length, top, bottom. The second row is a cat track: longer and higher than any piste.
            var rows = new List<float3> { new float3(1290f, 905.9f, 560f), new float3(2250f, 907.1f, 536.8f), new float3(float.NaN) };
            const float ft = DisplayUnits.FeetPerMeter;
            float summit = PosterRules.SummitOf(905.9f, rows), vertical = PosterRules.VerticalOf(summit, 536.767f, ft);
            string F(float m) => DisplayUnits.HeightText(m, true);
            check(summit == 907.1f && PosterRules.LongestOf(rows) == 2250f && float.IsNaN(PosterRules.SummitOf(float.NaN, rows)) && PosterRules.LongestOf(new List<float3>()) == -1f,
                "PT-facts", $"the summit is no lower than a listed trail's top and the longest trail is the table's ({F(summit)}, {PosterRules.LongestOf(rows)} m)");
            check(math.round(vertical * ft) == math.round(summit * ft) - math.round(536.767f * ft) && PosterRules.VerticalOf(float.NaN, 500f, ft) == -1f, "PT-facts",
                $"the printed vertical is the printed summit minus the printed base ({F(summit)} - {F(536.767f)} = {F(vertical)})");
            PosterRules.Facts fx = FactsOf(scene, Field.Of(scene.Main, scene.Back), out _, out _);
            PosterRules.BandLayout b = PosterRules.PlanBand(fx, PosterRules.PosterW);
            double sum = 0;
            int cells = 0, dashes = 0, seatTexts = 0;
            for (int i = 0; i < b.LiftShown; i++)
            {
                string c = fx.Lifts[i].Capacity;
                if (c == "–")
                    dashes++;
                else if (double.TryParse(c.Replace("/h", "").Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                {
                    sum += v;
                    cells++;
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(fx.Lifts[i].Type, @"^\d+-seat [a-z-]+$"))
                    seatTexts++;
            }
            string total = fx.StatValue[6].Replace("/h", "").Replace(",", "");
            if (b.LiftMore)
                check(true, "PT-cap", $"{scene.Name}: a \"more lifts\" row shows, so the rows need not reach the total");
            else if (double.TryParse(total, NumberStyles.Float, CultureInfo.InvariantCulture, out double tv))
                check(Math.Abs(sum - tv) <= 0.5 * cells + 0.5, "PT-cap", $"{scene.Name}: the {cells} capacity cells sum to {sum:#,0}/h, the Uphill capacity cell says {tv:#,0}/h");
            else
                check(cells == 0, "PT-cap", $"{scene.Name}: no capacity in the scene, so every lift shows a dash ({cells} numbers)");
            check(seatTexts == b.LiftShown, "PT-cap", $"{scene.Name}: every shown lift's type text carries its seat count ({seatTexts} of {b.LiftShown})");
            check(PosterRules.CapacityText("{CAP}/h", -1f, CultureInfo.InvariantCulture, "–") == "–" && PosterRules.CapacityText("{CAP}/h", 2400f, CultureInfo.InvariantCulture, "–") == "2,400/h"
                && PosterRules.TypeText("{SEATS}-seat {TYPE}", "Detachable", 6) == "6-seat detachable" && PosterRules.TypeText("{SEATS}-seat {TYPE}", "Tram", 0) == "Tram",
                "PT-cap", "capacity text: a dash for -1, thousands separator; type text: seats and a lower case word, the plain word without seats");
            check(dashes + cells == b.LiftShown, "PT-cap", $"{scene.Name}: every shown row has a capacity cell ({cells} numbers, {dashes} dashes)");
        }

        /// <summary>PB-space (T352a): the painted building footprints keep their gap. For every pair of buildings (and every building and lift
        /// station) within NeighborM, the painted half extents along the line between the centers plus the gap fit the distance, unless the
        /// true sizes already do not (then the building paints at true size, k = 1). Buildings never moved. The gap in poster pixels is an
        /// estimate from the content's extent (the painting spans about 76 % of the poster width).</summary>
        public static void SpaceTests(Prepared p, Action<bool, string, string> check, Action<string> info)
        {
            var bs = p.S.Buildings;
            int n = bs.Count, pairs = 0, tight = 0, bad = 0, grown = 0;
            float minGap = float.MaxValue;
            for (int i = 0; i < n; i++)
                if (p.BuildingK[i] > 1.0001f)
                    grown++;
            float stK = PanoramaRules.BuildingExaggeration(17f, false);
            for (int i = 0; i < n; i++)
            {
                BuildingIn a = bs[i];
                float2 pa = new float2(a.X, a.Z);
                for (int j = i + 1; j < n + p.Stations.Count; j++)
                {
                    bool st = j >= n;
                    float2 pb = st ? p.Stations[j - n].P : new float2(bs[j].X, bs[j].Z);
                    float wb = st ? 17f : bs[j].W, db = st ? 11f : bs[j].D, ab = st ? p.Stations[j - n].AngDeg : bs[j].AngleDeg, kb = st ? stK : p.BuildingK[j];
                    if (math.abs(pa.x - pb.x) >= PanoramaRules.NeighborM || math.abs(pa.y - pb.y) >= PanoramaRules.NeighborM)
                        continue;
                    pairs++;
                    float dist = math.distance(pa, pb);
                    float2 u = dist > 1e-3f ? (pb - pa) / dist : new float2(1f, 0f);
                    float gap = dist - PanoramaRules.HalfExtentAlong(u, a.W * p.BuildingK[i], a.D * p.BuildingK[i], a.AngleDeg) - PanoramaRules.HalfExtentAlong(u, wb * kb, db * kb, ab);
                    float need = PanoramaRules.SpacingGap(math.min(a.W, a.D) * p.BuildingK[i], math.min(wb, db) * kb);
                    if (gap >= need - 0.01f)
                    {
                        minGap = math.min(minGap, gap);
                        continue;
                    }
                    // too tight: only allowed when nothing can shrink any more (true size)
                    bool atTrue = p.BuildingK[i] <= 1.0001f && (st || p.BuildingK[j] <= 1.0001f);
                    if (atTrue)
                        tight++;
                    else
                        bad++;
                }
            }
            float span = math.max(p.ContentMax.x - p.ContentMin.x, p.ContentMax.y - p.ContentMin.y);
            float pxPerM = PosterRules.PosterW * 0.76f / math.max(span, 1f);
            info($"PB-space {p.S.Name}: {n} buildings, {grown} painted above true size, {pairs} close pairs, {tight} pairs tight at true size, smallest painted gap {(minGap == float.MaxValue ? 0f : minGap):F1} m, {PanoramaRules.SpacingGapM * pxPerM:F1} px per {PanoramaRules.SpacingGapM} m at 4096 (estimate)");
            check(bad == 0, "PB-space", $"{p.S.Name}: every close pair keeps its painted gap unless both paint at true size ({bad} pairs short)");
            check(PanoramaRules.SpacingGapM * pxPerM >= 2f, "PB-space", $"{p.S.Name}: the minimum gap is at least 2 px on the poster ({PanoramaRules.SpacingGapM * pxPerM:F1} px)");
            // the pure pair rule: two lodges 40 m apart shrink to fit, true size is the floor, a fixed station keeps its box, a far pair is untouched
            float2 r = PanoramaRules.SpacingPair(new float2(0f, 0f), 30f, 20f, 0f, 2.4f, new float2(40f, 0f), 30f, 20f, 0f, 2.4f, false);
            float hA = PanoramaRules.HalfExtentAlong(new float2(1f, 0f), 30f * r.x, 20f * r.x, 0f), hB = PanoramaRules.HalfExtentAlong(new float2(1f, 0f), 30f * r.y, 20f * r.y, 0f);
            check(r.x < 2.4f && r.x >= 1f && r.y < 2.4f && hA + hB + PanoramaRules.SpacingGap(20f * r.x, 20f * r.y) <= 40.01f, "PB-space", $"two lodges 40 m apart shrink (k {r.x:F2}, {r.y:F2}) to keep the gap");
            float2 tt = PanoramaRules.SpacingPair(new float2(0f, 0f), 30f, 20f, 0f, 2.4f, new float2(20f, 0f), 30f, 20f, 0f, 2.4f, false);
            check(tt.x == 1f && tt.y == 1f, "PB-space", "two lodges closer than their true size allows paint at true size (k = 1), never below");
            float2 fs = PanoramaRules.SpacingPair(new float2(0f, 0f), 30f, 20f, 0f, 2.4f, new float2(50f, 0f), 17f, 11f, 0f, 2.2f, true);
            check(fs.y == 2.2f && fs.x < 2.4f && fs.x >= 1f, "PB-space", $"a lift station keeps its painted box, the building gives way (k {fs.x:F2})");
            float2 far = PanoramaRules.SpacingPair(new float2(0f, 0f), 30f, 20f, 0f, 2.4f, new float2(190f, 0f), 30f, 20f, 0f, 2.4f, false);
            check(far.x == 2.4f && far.y == 2.4f, "PB-space", "a pair far apart keeps its exaggeration");
            check(PanoramaRules.LodgeScale == 2.4f, "PB-space", "the lodge scale is 2.4");
        }

        public static int[] FontBases() => s_Bases;

        /// <summary>PT-1..PT-4: the pure rules (file name, sizes, band layout, lettering). No fonts needed.</summary>
        public static void RuleTests(Action<bool, string, string> check)
        {
            var day = new DateTime(2026, 12, 5);
            check(PosterRules.FileName("{NAME} trail map {DATE}", "Corwen", day, 1, "Ski area") == "Corwen trail map 2026-12-05.png", "PT-1", "file name: area, words, ISO date, .png");
            check(PosterRules.FileName("{NAME} trail map {DATE}", "Corwen", day, 3, "Ski area") == "Corwen trail map 2026-12-05 (3).png", "PT-1", "the third try of a day gets \" (3)\"");
            check(PosterRules.FileName("{NAME} trail map {DATE}", "A/B: \"C\"?", day, 1, "Ski area") == "A B C trail map 2026-12-05.png", "PT-1", "path and reserved characters become spaces");
            check(PosterRules.FileName("{NAME} trail map {DATE}", "  ", day, 1, "Ski area") == "Ski area trail map 2026-12-05.png", "PT-1", "an empty name takes the fallback");
            check(PosterRules.FileName("broken", "Corwen", day, 1, "Ski area") == "Corwen trail map 2026-12-05.png", "PT-1", "a template without {NAME} falls back to the English one");
            check(PosterRules.SafeFilePart(new string('x', 200), "f").Length == 80, "PT-1", "names cut at 80 characters");

            PosterRules.Size p = PosterRules.SizeOf(PosterRules.SizePoster, 2560, 1440, true), pn = PosterRules.SizeOf(PosterRules.SizePoster, 2560, 1440, false);
            check(p.W == 4096 && p.H == 2560 && p.PaintH == 2560 - PosterRules.PosterBandH && p.Band, "PT-2", $"poster: 4096 x 2560, painting 4096 x {p.PaintH} over the default band");
            PosterRules.Size pc = PosterRules.SizeOf(PosterRules.SizePoster, 0, 0, true, 5000);
            check(pc.PaintH == 2560 - PosterRules.MaxBandH, "PT-2", "a band height past MaxBandH is clamped");
            check(pn.W == 4096 && pn.H == 2560 && pn.PaintH == 2560 && !pn.Band, "PT-2", "poster without labels: the clean painting at 4096 x 2560");
            PosterRules.Size s1 = PosterRules.SizeOf(PosterRules.SizeScreen, 2560, 1440, true), s2 = PosterRules.SizeOf(PosterRules.SizeScreen, 7680, 4320, true),
                s3 = PosterRules.SizeOf(PosterRules.SizeScreen, 0, 0, true), s4 = PosterRules.SizeOf(PosterRules.SizeScreen, 640, 480, true);
            check(s1.W == 2560 && s1.H == 1440 && !s1.Band, "PT-2", "screen: the window's size, no band");
            check(s2.W == 4096 && s2.H == 2304, "PT-2", $"screen above 4096 scales down to 4096 wide ({s2.W} x {s2.H})");
            check(s3.W == 1920 && s3.H == 1080, "PT-2", "screen size unknown: 1920 x 1080");
            check(s4.W == 960 && s4.H == 720, "PT-2", $"a tiny window scales up to 720 px tall ({s4.W} x {s4.H})");
            check(PosterRules.MemoryMb(p) < 1024f, "PT-2", $"poster working memory under 1 GB (estimate {PosterRules.MemoryMb(p):F0} MB; no labels {PosterRules.MemoryMb(pn):F0} MB)");

            PosterRules.BandLayout b = PosterRules.MetricsOf(p.W);
            bool even = math.abs(b.TitleX - b.Margin) < 0.01f && math.abs(b.StatsX - b.TitleX - b.TitleW - b.Gutter) < 0.01f && math.abs(b.KeyX - b.StatsX - b.ColW - b.Gutter) < 0.01f
                && math.abs(b.LiftsX - b.KeyX - b.KeyW - b.Gutter) < 0.01f && math.abs(b.LiftsX + b.LiftsW - (p.W - b.Margin)) < 0.5f
                && math.abs(b.TitleW / b.ColW - PosterRules.TitleShare) < 1e-4f && math.abs(b.LiftsW / b.ColW - PosterRules.LiftsShare) < 1e-4f;
            check(even, "PT-3", $"four band columns in the shares {PosterRules.TitleShare} : 1 : {PosterRules.KeyShare} : {PosterRules.LiftsShare} ({b.TitleW:F0}, {b.ColW:F0}, {b.KeyW:F0}, {b.LiftsW:F0} px) across the full width between the margins");
            check(math.abs(PosterRules.LiftShares1.Sum() - 1f) < 1e-4f && math.abs(PosterRules.LiftShares2.Sum() - 1f) < 1e-4f
                && math.abs(PosterRules.TitleShare + PosterRules.StatsShare + PosterRules.KeyShare + PosterRules.LiftsShare - 4f) < 1e-4f, "PT-3", "the band's and the lift table's column shares add up (4 and 1)");
            PosterRules.Facts SampleFacts(int lifts)
            {
                var f = new PosterRules.Facts();
                for (int i = 0; i < 4; i++)
                    f.Key.Add(new PosterRules.KeyRow { Shape = PosterRules.MarkCircle, Word = "x" });
                f.Services.Add("Lodges: 2");
                for (int i = 0; i < lifts; i++)
                    f.Lifts.Add(new PosterRules.LiftRow { Name = "Lift " + i, Type = "8-seat gondola", Length = "1.0 km", Ride = "4 min", Capacity = "2,400/h" });
                return f;
            }
            PosterRules.BandLayout b5 = PosterRules.PlanBand(SampleFacts(5), PosterRules.PosterW), b12 = PosterRules.PlanBand(SampleFacts(12), PosterRules.PosterW),
                b40 = PosterRules.PlanBand(SampleFacts(40), PosterRules.PosterW);
            int h5 = PosterRules.BandHeight(SampleFacts(5)), h40 = PosterRules.BandHeight(SampleFacts(40));
            check(b5.LiftCols == 1 && b5.LiftShown == 5 && !b5.LiftMore && b5.ContentH <= math.max(b5.TitleH, math.max(b5.StatsH, b5.KeyH)) + 0.01f, "PT-3",
                $"5 lifts: one sub-column inside the other columns' height (band {h5} px)");
            check(b12.LiftCols == 2 && b12.LiftShown == 12 && !b12.LiftMore, "PT-3", $"12 lifts: two sub-columns of {b12.LiftPerCol}");
            check(b40.LiftMore && b40.LiftShown == 2 * b40.LiftPerCol - 1 && h40 <= PosterRules.MaxBandH, "PT-3",
                $"40 lifts: {b40.LiftShown} rows and a \"more\" row, band {h40} px (at most {PosterRules.MaxBandH})");
            check(h5 >= PosterRules.MinBandH && h5 < 520, "PT-3", $"the band fits its content: {h5} px for a short lift list (was a fixed 660)");
            check(math.abs(b5.StatsH - (b5.HeadH + b5.ShareH + b5.StatGap + 2f * b5.StatRowH + b5.StatGap * 0.8f)) < 0.01f && b5.StatGap * 0.8f < b5.StatRowH * 0.5f, "PT-3",
                $"the two stats rows sit {b5.StatGap * 0.8f:F0} px apart (a row is {b5.StatRowH:F0} px)");
            // PT-11: the compass's N stays inside its disc and upright at every view azimuth
            bool inside = true;
            for (int az = 0; az < 360; az += 15)
            {
                var cmd = new List<float>();
                var strs = new List<string>();
                PosterRules.Compass(cmd, strs, "N", 4096, az, 120f);
                float cx = 0f, cy = 0f, r = 0f, tx = 0f, ty = 0f, tpx = 0f, ang = 1f;
                for (int k = 0; k + PosterRules.Stride - 1 < cmd.Count; k += PosterRules.Stride)
                {
                    if ((int)cmd[k] == PosterRules.OpDisc) { cx = cmd[k + 1]; cy = cmd[k + 2]; r = cmd[k + 3]; }
                    if ((int)cmd[k] == PosterRules.OpText) { tx = cmd[k + 2]; ty = cmd[k + 3]; tpx = cmd[k + 5]; ang = cmd[k + 11]; }
                }
                // the N's box: its center half a cap height over the pen, about 0.75 em wide, 0.7 em tall
                float2 nc = new float2(tx, ty - tpx * 0.35f);
                float reach = math.distance(nc, new float2(cx, cy)) + math.length(new float2(tpx * 0.375f, tpx * 0.35f));
                inside &= reach <= 0.92f * r && ang == 0f;   // r9: a margin of 8 % of the radius (the N touched the rim at 0.945)
            }
            check(inside, "PT-11", "the compass's N is upright and inside its disc (8 % margin) at all 24 view azimuths");
            // PT-12: the export's pure types walk clean under the warm-up (PanoramaSystem.Warm runs the same walk in game)
            SkiWarmUp.Result wr = SkiWarmUp.Run(new[] { typeof(PosterRules), typeof(PosterRules.Facts), typeof(PosterPng) }, null);
            check(wr.Stopped == null && wr.Refused == 0 && wr.Ours > 0, "PT-12", "the export's rules and PNG writer warm on .NET 8: " + wr.Text());

            PosterRules.Lettering lp = PosterRules.LetteringOf(p.PaintH), ls = PosterRules.LetteringOf(1080), lt = PosterRules.LetteringOf(720);
            check(lp.NamePx >= 32f && lp.NamePx * 0.7f >= 22f, "PT-4", $"poster names {lp.NamePx:F1} px (cap height {lp.NamePx * 0.7f:F0} px, about 8 pt at 300 dpi)");
            check(ls.NamePx >= 19f && lt.NamePx >= PosterRules.MinNamePx, "PT-4", $"screen names {ls.NamePx:F1} px at 1080, {lt.NamePx:F1} px at 720 (floor {PosterRules.MinNamePx})");
            ShareBarTest(check);
        }

        /// <summary>PT-16 (r10): the poster's share bar tells every rating apart as the map panel does (.mapShare): a track gap between
        /// segments, black a black bar with a soft edge, double black a thin black core in a bright edge. Slot 4 saw black and double black
        /// drawn as one black run. The bar's rects are rasterized here at the poster's size (pixel centers, alpha over).</summary>
        private static void ShareBarTest(Action<bool, string, string> check)
        {
            // even counts, and one of each beside 60 flat trails (a thin double black share keeps its black core)
            foreach (int[] counts in new[] { new[] { 2, 2, 2, 2, 2 }, new[] { 60, 1, 1, 1, 1 } })
            {
                ShareBarLook(counts, out int h, out int[] dark, out float[] edge, out bool gapTrack);
                string tag = $"counts {string.Join("/", counts)}";
                bool blackOk = dark[3] >= h / 2 && edge[3] > 100f && edge[3] < 180f;
                bool dblOk = dark[4] > 0 && dark[4] <= h / 3 + 1 && edge[4] > 200f;
                check(blackOk && dblOk && dark[4] < dark[3] && gapTrack, "PT-16",
                    $"share bar ({tag}): black is a black bar ({dark[3]} of {h} rows black, edge {edge[3]:F0}), double black a thin core ({dark[4]} rows, edge {edge[4]:F0}), track between them {(gapTrack ? "yes" : "NO")}");
                check(dark[0] == 0 && dark[1] == 0 && dark[2] == 0, "PT-16", $"share bar ({tag}): flat, green and blue are plain fills (no black rows)");
            }
        }

        /// <summary>The share bar at the poster's size for counts of flat, green, blue, black, double black, rasterized (pixel centers,
        /// alpha over): per segment the black rows at its center column and the top row's darkest channel, and whether the pixel halfway
        /// between the black and the double black segment is the track.</summary>
        private static void ShareBarLook(int[] counts, out int h, out int[] dark, out float[] edge, out bool gapTrack)
        {
            PosterRules.BandLayout b = PosterRules.MetricsOf(PosterRules.PosterW);
            var f = new PosterRules.Facts();
            float3[] colors = { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Black, PosterRules.DoubleBlack };
            int total = 0;
            for (int i = 0; i < 5; i++)
            {
                f.ShareCounts.Add(counts[i]);
                f.ShareColors.Add(colors[i]);
                total += counts[i];
            }
            int w = (int)math.ceil(b.ColW);
            h = (int)math.ceil(b.ShareH);
            var cmd = new List<float>();
            PosterRules.Rect(cmd, 0f, 0f, b.ColW, b.ShareH, PosterRules.Track);
            PosterRules.ShareBar(cmd, f, 0f, 0f, b.ColW, b.ShareH, total);
            var px = new float3[w * h];
            var segs = new List<float2>();   // each segment's outer rect (its first full-height opaque rect), x0..x1
            for (int k = 0; k + PosterRules.Stride - 1 < cmd.Count; k += PosterRules.Stride)
            {
                if ((int)cmd[k] != PosterRules.OpRect)
                    continue;
                float3 c = new float3(cmd[k + 5], cmd[k + 6], cmd[k + 7]);
                float a = cmd[k + 8];
                if (k > 0 && a >= 1f && cmd[k + 2] == 0f && cmd[k + 4] == b.ShareH && (segs.Count == 0 || cmd[k + 1] > segs[segs.Count - 1].x))
                    segs.Add(new float2(cmd[k + 1], cmd[k + 3]));
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (x + 0.5f >= cmd[k + 1] && x + 0.5f < cmd[k + 3] && y + 0.5f >= cmd[k + 2] && y + 0.5f < cmd[k + 4])
                            px[y * w + x] = c * a + px[y * w + x] * (1f - a);
            }
            dark = new int[5];
            edge = new float[5];
            gapTrack = false;
            if (segs.Count != 5)
                return;
            for (int s = 0; s < 5; s++)
            {
                int cx = (int)((segs[s].x + segs[s].y) * 0.5f);
                for (int y = 0; y < h; y++)
                    if (math.cmax(px[y * w + cx]) < 40f)
                        dark[s]++;
                edge[s] = math.cmin(px[cx]);   // the top row
            }
            int gx = (int)((segs[3].y + segs[4].x) * 0.5f);   // between black and double black
            gapTrack = segs[4].x - segs[3].y >= 2f && math.all(math.abs(px[(h / 2) * w + gx] - PosterRules.Track) < 1f);
        }

        /// <summary>The ends of the lift lines in picture px (the visible first and last points of each LineLift record).</summary>
        public static List<float2> LiftEnds(HFloats lines, int w, int paintH)
        {
            var ends = new List<float2>();
            int i = 0;
            while (i + 2 < lines.Count)
            {
                int kind = (int)lines.Get(i), n = (int)lines.Get(i + 2);
                int p0 = i + 3;
                if (kind == 1 && n >= 2)
                {
                    float2 a = new float2(lines.Get(p0), lines.Get(p0 + 1)), z = new float2(lines.Get(p0 + (n - 1) * 3), lines.Get(p0 + (n - 1) * 3 + 1));
                    ends.Add(a * new float2(w, paintH) / TrailMapRules.MapUnits);
                    ends.Add(z * new float2(w, paintH) / TrailMapRules.MapUnits);
                }
                i = p0 + n * 3;
            }
            return ends;
        }

        /// <summary>Labels (PosterWork.Placed boxes, turned) that cover a lift end within margin px.</summary>
        public static int OverLiftEnds(HFloats placed, List<float2> ends, float margin)
        {
            int hits = 0;
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                if (IsPath((int)placed.Get(k)))
                    continue;   // T352d: a name on a path has no box (PathChecks)
                if (IsPlate((int)placed.Get(k)) && placed.Get(k + 8) > 0f)
                    continue;   // T352f step 5: a last-resort plate may sit anywhere on its line (PB-num counts them)
                float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3));
                float hw = placed.Get(k + 4) * 0.5f + margin, hh = placed.Get(k + 5) * 0.5f + margin, a = math.radians(placed.Get(k + 6));
                float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x);
                foreach (float2 e in ends)
                {
                    float2 d = e - c;
                    if (math.abs(math.dot(d, u)) < hw && math.abs(math.dot(d, v)) < hh)
                        hits++;
                }
            }
            return hits;
        }

        /// <summary>The visible lift segments in picture px (both ends visible), from the overlay's LineLift records.</summary>
        public static List<float4> LiftSegments(HFloats lines, int w, int paintH)
        {
            var segs = new List<float4>();
            int i = 0;
            while (i + 2 < lines.Count)
            {
                int kind = (int)lines.Get(i), n = (int)lines.Get(i + 2), p0 = i + 3;
                if (kind == PanoramaPasses.LineLift)
                    for (int k = 0; k + 1 < n; k++)
                    {
                        int a = p0 + 3 * k, b = a + 3;
                        if (((int)lines.Get(a + 2) & PanoramaPasses.FlagVisible) == 0 || ((int)lines.Get(b + 2) & PanoramaPasses.FlagVisible) == 0)
                            continue;
                        float sx = w / (float)TrailMapRules.MapUnits, sy = paintH / (float)TrailMapRules.MapUnits;
                        segs.Add(new float4(lines.Get(a) * sx, lines.Get(a + 1) * sy, lines.Get(b) * sx, lines.Get(b + 1) * sy));
                    }
                i = p0 + n * 3;
            }
            return segs;
        }

        /// <summary>Placed labels whose text box (the box less its padding: the ink and the halo) a visible lift line crosses; their
        /// descriptions into <paramref name="which"/>.</summary>
        public static int OverLiftLines(HFloats placed, List<float4> segs, float pad, List<string> which)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            int hits = 0;
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                if (IsPath((int)placed.Get(k)))
                    continue;   // T352d: PathChecks
                if (IsPlate((int)placed.Get(k)))
                    continue;   // T352f step 5: a plate sits on its own line, over a lift only when no clean point was left (PB-num)
                float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3));
                float hw = placed.Get(k + 4) * 0.5f - pad, hh = placed.Get(k + 5) * 0.5f - pad * 0.5f, a = math.radians(placed.Get(k + 6));
                float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x);
                foreach (float4 sg in segs)
                {
                    float2 p = sg.xy - c, q = sg.zw - c;
                    if (PosterRules.SegmentInBox(new float2(math.dot(p, u), math.dot(p, v)),
                        new float2(math.dot(q, u), math.dot(q, v)), hw, hh))
                    {
                        hits++;
                        which.Add($"kind {(int)placed.Get(k)} #{(int)placed.Get(k + 1)} at {c.x:F0},{c.y:F0} ({placed.Get(k + 4):F0} x {placed.Get(k + 5):F0}, {placed.Get(k + 6):F0} deg) over {sg.x:F0},{sg.y:F0}-{sg.z:F0},{sg.w:F0}");
                        break;
                    }
                }
            }
            return hits;
        }

        /// <summary>The visible open trail segments in picture px (both ends visible and open, the stretches a reader sees painted), with their trail index.</summary>
        public static List<(int Index, float4 Seg)> TrailSegments(HFloats lines, int w, int paintH)
        {
            var segs = new List<(int, float4)>();
            int mask = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            int i = 0;
            while (i + 2 < lines.Count)
            {
                int kind = (int)lines.Get(i), index = (int)lines.Get(i + 1), n = (int)lines.Get(i + 2), p0 = i + 3;
                if (kind == PanoramaPasses.LineTrail)
                    for (int k = 0; k + 1 < n; k++)
                    {
                        int a = p0 + 3 * k, b = a + 3;
                        if (((int)lines.Get(a + 2) & mask) != mask || ((int)lines.Get(b + 2) & mask) != mask)
                            continue;
                        float sx = w / (float)TrailMapRules.MapUnits, sy = paintH / (float)TrailMapRules.MapUnits;
                        segs.Add((index, new float4(lines.Get(a) * sx, lines.Get(a + 1) * sy, lines.Get(b) * sx, lines.Get(b + 1) * sy)));
                    }
                i = p0 + n * 3;
            }
            return segs;
        }

        private static bool SegsCross(float2 a, float2 b, float2 c, float2 d)
        {
            float2 r = b - a, q = d - c;
            float den = r.x * q.y - r.y * q.x;
            if (math.abs(den) < 1e-6f)
                return false;
            float2 e = c - a;
            float t = (e.x * q.y - e.y * q.x) / den, u = (e.x * r.y - e.y * r.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// <summary>PT-20: the callouts' leaders (Placed floats 9, 10 = the anchor on the trail's own line): the number of callouts, those over the length cap
        /// or crossing more than the allowed other trails' lines (descriptions into <paramref name="which"/>).</summary>
        public static int LeaderChecks(Scene scene, HFloats placed, List<(int Index, float4 Seg)> segs, PosterRules.Lettering lt, out int callouts, List<string> which)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            int bad = 0;
            callouts = 0;
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                if ((int)placed.Get(k) != 0 || placed.Get(k + 9) < 0f)
                    continue;
                callouts++;
                int index = (int)placed.Get(k + 1);
                float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3)), a = new float2(placed.Get(k + 9), placed.Get(k + 10));
                float2 e = new float2(math.clamp(a.x, c.x - placed.Get(k + 4) * 0.5f, c.x + placed.Get(k + 4) * 0.5f), math.clamp(a.y, c.y - placed.Get(k + 5) * 0.5f, c.y + placed.Get(k + 5) * 0.5f));
                int cross = 0;
                foreach (var (si, sg) in segs)
                    if (si != index && SegsCross(a, e, sg.xy, sg.zw))
                        cross++;
                float len = math.distance(a, e);
                int band = index < scene.Trails.Count ? scene.Trails[index].Band : 0;
                int shape = PosterRules.MarkShape(band, band, false);
                float span = 2f * lt.PadPx + (shape == PosterRules.MarkNone ? 0f : PosterRules.MarkWidth(shape, lt.MarkPx) + lt.GapPx);
                bool right = placed.Get(k + 11) > 0.5f;
                bool attached = right ? a.x >= c.x + placed.Get(k + 4) * 0.5f - span - 0.5f : a.x <= c.x - placed.Get(k + 4) * 0.5f + span + 0.5f;
                string name = index < scene.Trails.Count ? scene.Trails[index].Name : "#" + index;
                if (len > lt.NamePx * PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxEm + 0.5f || cross > PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxCross || !attached)
                { bad++; which.Add($"\"{name}\" leader {len:F0} px, {cross} crossing(s), {(attached ? "at the mark end" : "NOT at the mark end")}"); }
            }
            return bad;
        }

        private static float PointSegDist(float2 p, float4 s)
        {
            float2 a = s.xy, d = s.zw - a;
            float t = math.clamp(math.dot(p - a, d) / math.max(1e-6f, math.dot(d, d)), 0f, 1f);
            return math.distance(p, a + d * t);
        }

        /// <summary>PT-18: placed trail names whose text box (less its padding) another trail's painted line crosses; PT-17: placed trail names whose
        /// mark (at the box's left end) has another trail's painted line nearer than its own. Descriptions into <paramref name="which"/>.</summary>
        public static void TrailNameChecks(Scene scene, HFloats placed, List<(int Index, float4 Seg)> segs, PosterRules.Lettering lt, out int covers, out int wrongMark, List<string> which)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            covers = 0; wrongMark = 0;
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                if ((int)placed.Get(k) != 0)
                    continue;
                int index = (int)placed.Get(k + 1), split = (int)placed.Get(k + 8);
                float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3));
                float w = placed.Get(k + 4), h = placed.Get(k + 5), ang = math.radians(placed.Get(k + 6));
                float2 u = new float2(math.cos(ang), math.sin(ang)), v = new float2(-u.y, u.x);
                string name = index < scene.Trails.Count ? scene.Trails[index].Name : "#" + index;
                float hw = w * 0.5f - lt.PadPx, hh = h * 0.5f - lt.PadPx * 0.5f;
                bool hit = false;
                foreach (var (si, sg) in segs)
                {
                    if (si == index) continue;
                    float2 p = sg.xy - c, q = sg.zw - c;
                    if (PosterRules.SegmentInBox(new float2(math.dot(p, u), math.dot(p, v)), new float2(math.dot(q, u), math.dot(q, v)), hw, hh))
                    { hit = true; which.Add($"PT-18 \"{name}\" at {c.x:F0},{c.y:F0} covers trail #{si}'s line"); break; }
                }
                if (hit) covers++;
                int band = index < scene.Trails.Count ? scene.Trails[index].Band : 0;
                int shape = PosterRules.MarkShape(band, band, false);
                if (shape == PosterRules.MarkNone)
                    continue;
                float mw = PosterRules.MarkWidth(shape, lt.MarkPx);
                bool callout = placed.Get(k + 9) >= 0f;
                float2 mc = c + u * ((placed.Get(k + 11) > 0.5f ? 1f : -1f) * (w * 0.5f - lt.PadPx - mw * 0.5f)) + (split > 0 ? new float2(0f, -lt.NamePx * 1.12f * 0.5f) : float2.zero);
                float own = float.MaxValue, other = float.MaxValue;
                int nearest = -1;
                foreach (var (si, sg) in segs)
                {
                    float d = PointSegDist(mc, sg);
                    if (si == index) own = math.min(own, d);
                    else if (d < other) { other = d; nearest = si; }
                }
                if (!callout && own < float.MaxValue && other < own)
                {
                    wrongMark++;
                    which.Add($"PT-17 \"{name}\": the mark at {mc.x:F0},{mc.y:F0} is {other:F0} px from trail #{nearest}'s line and {own:F0} px from its own");
                }
            }
        }

        /// <summary>T352d: a name set along a line (a road's, a trail's own) rather than in a box.</summary>
        public static bool IsPath(int kind) => kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoad || kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrailPath;

        /// <summary>T352f step 5: a number plate (PosterWork KindDisc).</summary>
        public static bool IsPlate(int kind) => kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindDisc;

        private static float PolyDist(float2 p, List<float4> segs)
        {
            float best = float.MaxValue;
            foreach (float4 s in segs)
                best = math.min(best, PointSegDist(p, s));
            return best;
        }

        /// <summary>The segments of the overlay's records of one kind and index (every point: a road's own line, seen or not), picture px.</summary>
        public static List<float4> RecordSegments(HFloats lines, int kind, int index, int w, int paintH)
        {
            var segs = new List<float4>();
            float sx = w / (float)TrailMapRules.MapUnits, sy = paintH / (float)TrailMapRules.MapUnits;
            for (int i = 0; i + 2 < lines.Count; i += 3 + 3 * (int)lines.Get(i + 2))
            {
                if ((int)lines.Get(i) != kind || (int)lines.Get(i + 1) != index)
                    continue;
                int n = (int)lines.Get(i + 2);
                for (int k = 0; k + 1 < n; k++)
                    segs.Add(new float4(lines.Get(i + 3 + 3 * k) * sx, lines.Get(i + 4 + 3 * k) * sy, lines.Get(i + 6 + 3 * k) * sx, lines.Get(i + 7 + 3 * k) * sy));
            }
            return segs;
        }

        /// <summary>T352d gates on the names set along a line, sampled every 2 px along each text's middle line (PosterWork.PathPoint):
        /// PT-21 a trail name along its own line stays beside it, PT-17 its mark is nearer its own line than any other, PT-18 its text covers
        /// no other trail's line, PT-10 / PT-7 no lift line or lift end; PB-road a road name sits beside its own road, over no trail or lift
        /// line and no other name, a highway tag is a box centered on its own road, crossing no trail or lift line, and every road the
        /// painting names is named once at most.</summary>
        public static void PathChecks(Scene scene, Result r, PosterRules.Lettering lt, string tag, Action<bool, string, string> check, Action<string> info)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            HFloats placed = r.Placements;
            var trails = TrailSegments(r.Lines, r.W, r.PaintH);
            var lifts = LiftSegments(r.Lines, r.W, r.PaintH);
            var ends = LiftEnds(r.Lines, r.W, r.PaintH);
            int paths = 0, roads = 0, tags = 0, badFollow = 0, badMark = 0, badCover = 0, badLift = 0, roadOff = 0, roadOver = 0, tagBad = 0;
            var why = new List<string>();
            var roadNames = new HashSet<int>();
            int twice = 0;
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                int kind = (int)placed.Get(k), index = (int)placed.Get(k + 1);
                if (kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTag)
                {
                    tags++;
                    if (!roadNames.Add(index)) twice++;
                    float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3));
                    float hw = placed.Get(k + 4) * 0.5f, hh = placed.Get(k + 5) * 0.5f;
                    float onRoad = PolyDist(c, RecordSegments(r.Lines, PanoramaPasses.LineRoad, index, r.W, r.PaintH));
                    bool crosses = false;
                    foreach (var (_, sg) in trails)
                        crosses |= PosterRules.SegmentInBox(sg.xy - c, sg.zw - c, hw, hh);
                    foreach (float4 sg in lifts)
                        crosses |= PosterRules.SegmentInBox(sg.xy - c, sg.zw - c, hw, hh);
                    if (onRoad > 1.5f || crosses || hw <= 0f || hh <= 0f)
                    {
                        tagBad++;
                        why.Add($"tag #{index} at {c.x:F0},{c.y:F0}: {onRoad:F1} px from its road{(crosses ? ", crosses a trail or lift line" : "")}");
                    }
                    continue;
                }
                if (!IsPath(kind))
                    continue;
                bool road = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoad;
                float off = math.abs(placed.Get(k + 8)), textW = placed.Get(k + 7);
                float px = road ? lt.RoadPx : lt.NamePx, ink = px * 0.35f;
                List<float4> own = road ? RecordSegments(r.Lines, PanoramaPasses.LineRoad, index, r.W, r.PaintH) : trails.FindAll(x => x.Index == index).ConvertAll(x => x.Seg);
                float worstFollow = 0f, nearOther = float.MaxValue, nearLift = float.MaxValue, nearEnd = float.MaxValue;
                int overName = 0;
                for (float t = 0f; t <= textW; t += 2f)
                {
                    float2 p = r.Work.PathPoint(k, t, out _);
                    worstFollow = math.max(worstFollow, PolyDist(p, own) - off);
                    foreach (var (si, sg) in trails)
                        if (road || si != index)
                            nearOther = math.min(nearOther, PointSegDist(p, sg));
                    nearLift = math.min(nearLift, PolyDist(p, lifts));
                    foreach (float2 e in ends)
                        nearEnd = math.min(nearEnd, math.distance(p, e));
                    if (road)
                        for (int q = 0; q + S - 1 < placed.Count; q += S)
                        {
                            int qk = (int)placed.Get(q);
                            if (q == k || IsPath(qk))
                                continue;
                            float2 qc = new float2(placed.Get(q + 2), placed.Get(q + 3)), d = p - qc;
                            float qa = math.radians(placed.Get(q + 6));
                            float2 u = new float2(math.cos(qa), math.sin(qa)), v = new float2(-u.y, u.x);
                            if (math.abs(math.dot(d, u)) < placed.Get(q + 4) * 0.5f + ink && math.abs(math.dot(d, v)) < placed.Get(q + 5) * 0.5f + ink)
                                overName++;
                        }
                }
                string name = road ? NameOf(scene, index) : index < scene.Trails.Count ? scene.Trails[index].Name : "#" + index;
                if (road)
                {
                    roads++;
                    if (!roadNames.Add(index)) twice++;
                    if (worstFollow > px * 0.6f) { roadOff++; why.Add($"road \"{name}\" strays {worstFollow:F1} px past its offset from its road"); }
                    if (nearOther < ink || nearLift < ink || overName > 0) { roadOver++; why.Add($"road \"{name}\": {nearOther:F1} px from a trail line, {nearLift:F1} px from a lift line, {overName} sample(s) over another name"); }
                    continue;
                }
                paths++;
                if (worstFollow > lt.NamePx * 0.6f) { badFollow++; why.Add($"PT-21 \"{name}\" strays {worstFollow:F1} px past its offset from its own line"); }
                if (nearOther < ink) { badCover++; why.Add($"PT-18 \"{name}\" along its line comes {nearOther:F1} px to another trail's line"); }
                if (nearLift < ink || nearEnd < lt.NamePx * 0.5f) { badLift++; why.Add($"PT-10 \"{name}\" along its line comes {nearLift:F1} px to a lift line, {nearEnd:F1} px to a lift end"); }
                int band = index < scene.Trails.Count ? scene.Trails[index].Band : 0;
                int shape = PosterRules.MarkShape(band, band, false);
                if (shape != PosterRules.MarkNone)
                {
                    float2 m = r.Work.PathPoint(k, -(lt.GapPx + PosterRules.MarkWidth(shape, lt.MarkPx) * 0.5f), out _);
                    float mine = float.MaxValue, other = float.MaxValue;
                    foreach (var (si, sg) in trails)
                    {
                        float d = PointSegDist(m, sg);
                        if (si == index) mine = math.min(mine, d); else other = math.min(other, d);
                    }
                    if (mine < float.MaxValue && other < mine) { badMark++; why.Add($"PT-17 \"{name}\" along its line: the mark is {other:F0} px from another trail's line and {mine:F0} px from its own"); }
                }
            }
            info($"export {tag}: {paths} trail name(s) along their own line, {roads} road name(s) along their road, {tags} highway tag(s), road names dropped {r.RoadsDropped}; hand face {(r.Hand ? "yes" : "no (option C: the game's bold capitals, sketch treatment)")}");
            check(badFollow == 0 && badMark == 0 && badCover == 0 && badLift == 0, "PT-21", $"{tag}: each of the {paths} trail names along its own line stays beside it, its mark nearer its own line, off other trails' and lift lines ({badFollow + badMark + badCover + badLift}{(why.Count > 0 ? ": " + string.Join("; ", why.FindAll(x => x.StartsWith("PT"))) : "")})");
            check(roadOff == 0, "PB-road", $"{tag}: each of the {roads} road names sits beside its own road ({roadOff})");
            check(roadOver == 0, "PB-road", $"{tag}: no road name over a trail line, a lift line or another name ({roadOver}{(roadOver > 0 ? ": " + string.Join("; ", why.FindAll(x => x.StartsWith("road"))) : "")})");
            check(tagBad == 0, "PB-road", $"{tag}: each of the {tags} highway tags is a box on its own road, off every trail and lift line ({tagBad}{(tagBad > 0 ? ": " + string.Join("; ", why.FindAll(x => x.StartsWith("tag"))) : "")})");
            check(twice == 0, "PB-road", $"{tag}: every road is named once at most ({twice} repeated)");
            NameCapChecks(scene, r, tag, check, info);

            // PT-22 (T352d, test slot 6: Falcon Plunge on the village roofs): no trail name box (flat, turned, callout or along its line) over a
            // painted building's box (LineBox, corners 0 and 2). A clean pass keeps off the roofs; only the lift-crossing passes may take them.
            var roofs = new List<float4>();
            float rx = r.W / (float)TrailMapRules.MapUnits, ry = r.PaintH / (float)TrailMapRules.MapUnits;
            for (int i = 0; i + 2 < r.Lines.Count; i += 3 + 3 * (int)r.Lines.Get(i + 2))
                if ((int)r.Lines.Get(i) == PanoramaPasses.LineBox && (int)r.Lines.Get(i + 2) >= 4 && ((int)r.Lines.Get(i + 5) & PanoramaPasses.FlagVisible) != 0)
                {
                    float ax = r.Lines.Get(i + 3) * rx, ay = r.Lines.Get(i + 4) * ry, bx = r.Lines.Get(i + 9) * rx, by = r.Lines.Get(i + 10) * ry;
                    roofs.Add(new float4(math.min(ax, bx), math.min(ay, by), math.max(ax, bx), math.max(ay, by)));
                }
            var onRoofs = new List<string>();
            for (int k = 0; k + S - 1 < placed.Count; k += S)
            {
                int kind = (int)placed.Get(k), index = (int)placed.Get(k + 1);
                bool trailPath = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrailPath;
                if (kind != PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrail && !trailPath)
                    continue;
                // the text's samples: along the path, or over the turned box's area (a grid of 9 x 3 points inside it)
                var pts = new List<float2>();
                if (trailPath)
                    for (float t = 0f; t <= placed.Get(k + 7); t += 4f)
                        pts.Add(r.Work.PathPoint(k, t, out _));
                else
                {
                    float2 c = new float2(placed.Get(k + 2), placed.Get(k + 3));
                    float a = math.radians(placed.Get(k + 6)), hw = placed.Get(k + 4) * 0.4f, hh = placed.Get(k + 5) * 0.3f;
                    float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x);
                    for (int gx = -4; gx <= 4; gx++)
                        for (int gy = -1; gy <= 1; gy++)
                            pts.Add(c + u * (hw * gx / 4f) + v * (hh * gy));
                }
                int hit = 0;
                foreach (float2 p in pts)
                    foreach (float4 b in roofs)
                        if (p.x > b.x && p.x < b.z && p.y > b.y && p.y < b.w) { hit++; break; }
                if (hit > 0)
                    onRoofs.Add($"\"{(index < scene.Trails.Count ? scene.Trails[index].Name : "#" + index)}\" ({hit} of {pts.Count} samples)");
            }
            info($"PT-22 {tag}: {roofs.Count} visible building boxes, {onRoofs.Count} trail name(s) over them");
            check(onRoofs.Count == 0, "PT-22", $"{tag}: no trail name over the painted buildings ({roofs.Count} visible building boxes; {onRoofs.Count} name(s){(onRoofs.Count > 0 ? ": " + string.Join(", ", onRoofs) : "")})");
        }

        private static string NameOf(Scene scene, int lineIndex)
        {
            int n = PanoramaRoads.LineName(lineIndex);
            return n >= 0 && n < scene.RoadNames.Count ? scene.RoadNames[n] : "#" + n;
        }

        /// <summary>T352d RD: the road selection on a scene file with named roads (Scene.SelectRoads, PanoramaRoads.SelectRoads): the access road
        /// found from the base to the first major road, a road split in edges joined into one record per name, the highway kept, a small road
        /// far from the resort dropped. The fixture's names: Lodge Road (access), Valley Road (two edges), Route 9 (highway), Mill Lane (far).</summary>
        public static void RoadSelectChecks(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            KindTable(check);
            RibbonTables(check);
            PairTable(check);
            PairScene(scene, check, info);
            if (scene.RoadNames.Count == 0)
                return;
            int Records(string name, int kind) => scene.Roads.FindAll(x => x.Name >= 0 && scene.RoadNames[x.Name] == name && (kind < 0 || x.Kind == kind)).Count;
            var kept = new List<string>();
            foreach (RoadIn rd in scene.Roads)
                kept.Add($"{(rd.Name >= 0 ? scene.RoadNames[rd.Name] : "(no name)")} kind {rd.Kind} {rd.Pts.Length} pts");
            info($"RD road selection: {scene.RoadsIn} roads in the scene file, {scene.Roads.Count} kept: {string.Join("; ", kept)}");
            if (scene.RoadSpeeds > 0)
            {
                // RD-7 (T356): a captured scene (speeds from the game): small roads exist and none is named; the base has its access road
                int small = scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindSmall).Count, smallNamed = scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindSmall && x.Name >= 0).Count;
                int access = scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindAccess).Count;
                info($"RD-7 {scene.Name}: {scene.RoadSpeeds} edges with the game's speed; kept {small} small, {scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindMajor).Count} major, " +
                     $"{scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindHighway).Count} highway, {access} access record(s): " +
                     string.Join(", ", scene.Roads.FindAll(x => x.Kind == PanoramaRoads.KindAccess).ConvertAll(x => x.Name >= 0 ? scene.RoadNames[x.Name] : "(no name)")));
                check(small > 0, "RD-7", $"{scene.Name}: the alleys, lanes and small streets near the resort are small roads ({small} records; slot 7: 0 of 442)");
                check(smallNamed == 0, "RD-7", $"{scene.Name}: no small road carries a name on the map ({smallNamed})");
                check(access > 0, "RD-7", $"{scene.Name}: the base has an access road ({access} records)");
            }
            if (!scene.RoadNames.Contains("Lodge Road"))
                return;   // a recaptured scene: the selection is the game's; only the fixture knows the answer
            check(Records("Lodge Road", PanoramaRoads.KindAccess) == 1, "RD-1", "the small road from the lodge to the valley road is kept as the access road");
            check(Records("Valley Road", PanoramaRoads.KindMajor) == 1, "RD-2", "the valley road's two edges are joined into one record");
            check(Records("Route 9", PanoramaRoads.KindHighway) == 1, "RD-3", "the highway is kept as a highway");
            check(Records("Mill Lane", -1) == 0, "RD-4", "the small road far from the resort is dropped");
            check(scene.Roads.Count > 0 && scene.Roads[0].Kind == PanoramaRoads.KindAccess, "RD-5", "the access road comes first (a full list drops the far roads)");
        }

        /// <summary>PB-pair (T356 fix round, critique H1) as a table: two one-way highway records side by side 24 m apart become ONE record on
        /// their mid line (width both carriageways and the gap); one road split in two records end to end stays two records (no partner); two
        /// major roads of different names side by side stay apart.</summary>
        private static void PairTable(Action<bool, string, string> check)
        {
            HFloats Rec(params (float W, int Kind, int Name, float X0, float Z0, float X1, float Z1)[] recs)
            {
                HFloats t = HFloats.New();
                foreach (var r in recs)
                {
                    const int n = 9;
                    t.Add(n); t.Add(r.W); t.Add(r.Kind); t.Add(r.Name);
                    for (int i = 0; i < n; i++)
                    {
                        t.Add(math.lerp(r.X0, r.X1, i / (n - 1f))); t.Add(0f); t.Add(math.lerp(r.Z0, r.Z1, i / (n - 1f)));
                    }
                }
                return t;
            }
            int Recs(ref HFloats t)
            {
                int c = 0;
                for (int at = 0; at + PanoramaRoads.Head <= t.Count; at = PanoramaRoads.Next(ref t, at))
                    c++;
                return c;
            }
            HFloats tmp = HFloats.New();
            HFloats a = Rec((12f, PanoramaRoads.KindHighway, 0, -400f, 0f, 400f, 0f), (12f, PanoramaRoads.KindHighway, 1, 400f, 24f, -400f, 24f));
            int wa = PanoramaRoads.PairCarriageways(ref a, ref tmp, 100000);
            float midZ = Recs(ref a) == 1 ? PanoramaRoads.Pt(ref a, 0, 4).z : float.NaN, wid = Recs(ref a) == 1 ? a.Get(1) : 0f;
            check(wa == 1 && math.abs(midZ - 12f) < 0.5f && math.abs(wid - 36f) < 0.5f, "PB-pair",
                $"two one-way highways 24 m apart are one ribbon on their mid line ({wa} record(s), mid z {midZ:F1} m, width {wid:F1} m; want 1, 12, 36)");
            HFloats b = Rec((12f, PanoramaRoads.KindHighway, 0, -400f, 0f, 0f, 0f), (12f, PanoramaRoads.KindHighway, 0, 0f, 0f, 400f, 0f));
            int wb = PanoramaRoads.PairCarriageways(ref b, ref tmp, 100000);
            check(wb == 2 && b.Get(1) == 12f, "PB-pair", $"one highway in two records end to end stays two records of its own width ({wb})");
            HFloats c = Rec((24f, PanoramaRoads.KindMajor, 3, -400f, 0f, 400f, 0f), (24f, PanoramaRoads.KindMajor, 4, -400f, 30f, 400f, 30f));
            int wc = PanoramaRoads.PairCarriageways(ref c, ref tmp, 100000);
            check(wc == 2, "PB-pair", $"two major roads of different names side by side stay two roads ({wc})");
        }

        /// <summary>PB-pair (T356 fix round, critique H1) on a scene: after the selection no two highway records (nor two major records of one
        /// name) run side by side (parallel, within PanoramaRoads.PairMaxM, at least PairMinM apart) for longer than PanoramaRoads.PairFillM.</summary>
        private static void PairScene(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            var bad = new List<string>();
            float twin = 0f;
            for (int ia = 0; ia < scene.Roads.Count; ia++)
                for (int ib = ia + 1; ib < scene.Roads.Count; ib++)
                {
                    RoadIn ra = scene.Roads[ia], rb = scene.Roads[ib];
                    bool pairs = ra.Kind == rb.Kind && (ra.Kind == PanoramaRoads.KindHighway || ra.Kind == PanoramaRoads.KindMajor && ra.Name >= 0 && ra.Name == rb.Name);
                    if (!pairs)
                        continue;
                    float run = 0f;
                    for (int i = 0; i + 1 < ra.Pts.Length; i++)
                    {
                        float2 p = (ra.Pts[i].xz + ra.Pts[i + 1].xz) * 0.5f, d = math.normalizesafe(ra.Pts[i + 1].xz - ra.Pts[i].xz);
                        bool side = false;
                        for (int k = 0; k + 1 < rb.Pts.Length && !side; k++)
                        {
                            float2 q0 = rb.Pts[k].xz, e = rb.Pts[k + 1].xz - q0;
                            float l2 = math.lengthsq(e);
                            if (l2 < 1e-4f)
                                continue;
                            float t = math.dot(p - q0, e) / l2;
                            float dd = math.distance(q0 + e * t, p);
                            side = t >= 0f && t <= 1f && dd >= PanoramaRoads.PairMinM && dd <= PanoramaRoads.PairMaxM && math.abs(math.dot(d, e / math.sqrt(l2))) >= PanoramaRoads.PairCos;
                        }
                        if (side)
                            run += math.distance(ra.Pts[i].xz, ra.Pts[i + 1].xz);
                    }
                    twin = math.max(twin, run);
                    if (run > PanoramaRoads.PairFillM)
                        bad.Add($"records {ia} and {ib} (kind {ra.Kind}) side by side for {run:F0} m");
                }
            info($"PB-pair {scene.Name}: the longest side-by-side stretch of two road records after the pairing: {twin:F0} m");
            check(bad.Count == 0, "PB-pair", $"{scene.Name}: no divided road drawn as two ribbons (no two records side by side over {PanoramaRoads.PairFillM:F0} m) ({bad.Count}{(bad.Count > 0 ? ": " + string.Join("; ", bad) : "")})");
        }

        /// <summary>RD-6 (T356, test slot 7 FAIL 4): PanoramaRoads.KindOf on the speeds the slot 7 roads capture read on Corwen
        /// (docs research field 2026-12-06 test-slot-7 b1/roads-corwen-capture.json: prefab, RoadData.m_SpeedLimit m/s, UseHighwayRules).</summary>
        private static void KindTable(Action<bool, string, string> check)
        {
            var rows = new (string Prefab, float Mps, bool Highway, int Kind)[]
            {
                ("Highway Oneway - 3 lanes", 66.67f, true, PanoramaRoads.KindHighway),
                ("Highway Oneway - 2 lanes", 66.67f, true, PanoramaRoads.KindHighway),
                ("Highway Twoway - 2 lanes", 55.56f, true, PanoramaRoads.KindHighway),
                ("Highway Twoway - 4 lanes", 55.56f, true, PanoramaRoads.KindHighway),
                ("Highway Oneway - 1 lane", 44.44f, true, PanoramaRoads.KindHighway),
                ("Medium Road", 27.78f, false, PanoramaRoads.KindMajor),
                ("Small Road", 22.22f, false, PanoramaRoads.KindSmall),
                ("Small Road Asymmetric", 22.22f, false, PanoramaRoads.KindSmall),
                ("Alley", 16.67f, false, PanoramaRoads.KindSmall),
                ("Alley Oneway", 16.67f, false, PanoramaRoads.KindSmall),
                ("Gravel Road", 16.67f, false, PanoramaRoads.KindSmall),
            };
            var bad = new List<string>();
            foreach (var row in rows)
                if (PanoramaRoads.KindOf(row.Highway, row.Mps) != row.Kind)
                    bad.Add($"{row.Prefab} {row.Mps} m/s -> {PanoramaRoads.KindOf(row.Highway, row.Mps)}, want {row.Kind}");
            check(bad.Count == 0, "RD-6", $"the road kinds by the game's speed (slot 7 Corwen: highways highway, the medium road major, small roads, alleys and gravel small) ({string.Join("; ", bad)})");
        }

        /// <summary>PB-ribbon and PB-lot (T356) as tables. PB-ribbon: the road surface is an unsaturated warm gray, far from every trail ink
        /// (no road in a trail color) and lighter than the black ink; the casing and center line are pale; a small road is narrower than a major
        /// road, a highway wider. PB-lot: a lot's patch has its spaces' area, lies along its road, keeps off the road's edge and links to it.</summary>
        private static void RibbonTables(Action<bool, string, string> check)
        {
            float3 ink = PanoramaPasses.RoadInk;
            float sat = (math.cmax(ink) - math.cmin(ink)) / math.cmax(ink);
            float nearest = float.MaxValue;
            for (int c = 1; c <= 5; c++)
                nearest = math.min(nearest, math.distance(ink, PanoramaPasses.TrailInk(c)));
            float lum = math.dot(ink, new float3(0.2126f, 0.7152f, 0.0722f));
            check(sat < 0.2f && nearest > 90f && lum > 90f && lum < 200f, "PB-ribbon",
                $"the road surface {ink} is a warm gray (saturation {sat:F2} under 0.2), at least 90 from every trail ink ({nearest:F0}), luma {lum:F0} between the black ink and the snow");
            check(math.cmin(PanoramaPasses.RoadCasing) > 230f && math.cmin(PanoramaPasses.RoadCenter) > 210f, "PB-ribbon", "the casing and the highway center line are pale");
            check(PanoramaPasses.RoadSmallShare < 1f && PanoramaPasses.RoadHighwayPx > 0f && PanoramaPasses.RoadCenterShare < 0.5f, "PB-ribbon",
                "a small road is narrower than a major road, a highway wider, its center line under half its width");
            // PB-lot: a straight road along x (z = 0, 10 m wide), a 120-space lot whose point lies 10 m off it
            HFloats road = HFloats.New();
            road.Add(2); road.Add(10f); road.Add(PanoramaRoads.KindMajor); road.Add(-1);
            road.Add(-200f); road.Add(0f); road.Add(0f); road.Add(200f); road.Add(0f); road.Add(0f);
            PanoramaRoads.Lot lot = PanoramaRoads.LotBox(new float2(5f, 10f), 120, ref road);
            float area = 4f * lot.HalfL * lot.HalfW, want = 120 * PanoramaRoads.LotM2PerSpace;
            check(math.abs(area - want) < want * 0.05f, "PB-lot", $"a lot's patch has its spaces' area ({area:F0} m2, want {want:F0})");
            check(math.abs(lot.U.y) < 1e-3f && lot.HalfL >= lot.HalfW, "PB-lot", "a lot lies along its road (the long side)");
            check(lot.C.y - lot.HalfW >= 5f + PanoramaRoads.LotGapM - 0.01f && lot.C.y > 0f, "PB-lot", $"a lot keeps off the road's edge on its own side (near edge at {lot.C.y - lot.HalfW:F1} m)");
            check(lot.HasLink == 1 && math.abs(lot.Join.y) < 5f && math.abs(lot.Edge.y - (lot.C.y - lot.HalfW)) < 0.01f, "PB-lot", "a lot links to its road");
            HFloats hw = HFloats.New();
            hw.Add(2); hw.Add(16f); hw.Add(PanoramaRoads.KindHighway); hw.Add(-1);
            hw.Add(-200f); hw.Add(0f); hw.Add(0f); hw.Add(200f); hw.Add(0f); hw.Add(0f);
            check(PanoramaRoads.LotBox(new float2(5f, 10f), 120, ref hw).HasLink == 0, "PB-lot", "a lot never links to a highway");
        }

        /// <summary>PB-names (T356, the painted map's rule; slot 7 Corwen: 11 boxed tags over the base): at most PanoramaRoads.NamesPoster road
        /// names, at most TagsMax highway tags, at most one access name, and no road name or tag but the access road's over the base village
        /// cluster (PanoramaRoads.BaseCluster around the base spot), on every poster.</summary>
        public static void NameCapChecks(Scene scene, Result r, string tag, Action<bool, string, string> check, Action<string> info)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            int names = 0, tags = 0, access = 0, inBase = 0;
            var why = new List<string>();
            float4 cl = default;
            bool hasCl = false;
            for (int i = 0; i + 4 < r.Spots.Count; i += 5)
                if ((int)r.Spots.Get(i) == PanoramaPasses.SpotBase && PanoramaRoads.BaseCluster(ref r.Lines, new float2(r.Spots.Get(i + 1), r.Spots.Get(i + 2)), out float4 u))
                {
                    float sx = r.W / (float)TrailMapRules.MapUnits, sy = r.PaintH / (float)TrailMapRules.MapUnits;
                    cl = new float4(u.x * sx, u.y * sy, u.z * sx, u.w * sy);
                    hasCl = true;
                }
            for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
            {
                int kind = (int)r.Placements.Get(k), index = (int)r.Placements.Get(k + 1);
                bool isTag = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTag;
                bool plain = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoadPlain;   // T356 fix round: a box too
                if (!isTag && !plain && kind != PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoad)
                    continue;
                names++;
                if (isTag) tags++;
                bool acc = PanoramaRoads.LineKind(index) == PanoramaRoads.KindAccess;
                if (acc) access++;
                if (!hasCl || acc)
                    continue;
                bool over = false;
                if (isTag || plain)
                {
                    float2 c = new float2(r.Placements.Get(k + 2), r.Placements.Get(k + 3));
                    float hw = r.Placements.Get(k + 4) * 0.5f, hh = r.Placements.Get(k + 5) * 0.5f;
                    over = c.x + hw > cl.x && c.x - hw < cl.z && c.y + hh > cl.y && c.y - hh < cl.w;
                }
                else
                    for (float t = 0f; t <= r.Placements.Get(k + 7) && !over; t += 3f)
                    {
                        float2 p = r.Work.PathPoint(k, t, out _);
                        over = p.x > cl.x && p.x < cl.z && p.y > cl.y && p.y < cl.w;
                    }
                if (over)
                {
                    inBase++;
                    why.Add(NameOf(scene, index));
                }
            }
            info($"PB-names {tag}: {names} road name(s) ({tags} tag(s), {access} access), dropped {r.RoadsDropped}; base cluster " +
                 (hasCl ? $"{cl.x:F0},{cl.y:F0} - {cl.z:F0},{cl.w:F0}" : "none"));
            check(names <= PanoramaRoads.NamesPoster && names - access <= PanoramaRoads.NamesPoster - 1 && tags <= PanoramaRoads.TagsMax && access <= 1, "PB-names",
                $"{tag}: at most {PanoramaRoads.NamesPoster} road names ({names}), {PanoramaRoads.NamesPoster - 1} besides the access road ({names - access}), " +
                $"{PanoramaRoads.TagsMax} highway tag ({tags}), one access name ({access})");
            check(inBase == 0, "PB-names", $"{tag}: no road name or tag but the access road's over the base village ({inBase}{(why.Count > 0 ? ": " + string.Join(", ", why) : "")})");
            // T356 fix round: a highway tag sits on its own road only (no other road's line under it: never on a junction); the access road's
            // plain label crosses no road and sits beside its road (its box within two name heights of the road's line)
            var badBox = new List<string>();
            for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
            {
                int kind = (int)r.Placements.Get(k), index = (int)r.Placements.Get(k + 1);
                bool isTag = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTag, plain = kind == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoadPlain;
                if (!isTag && !plain)
                    continue;
                float2 c = new float2(r.Placements.Get(k + 2), r.Placements.Get(k + 3));
                float hw = r.Placements.Get(k + 4) * 0.5f, hh = r.Placements.Get(k + 5) * 0.5f, near = float.MaxValue;
                for (int at = 0; at + 2 < r.Lines.Count; at += 3 + 3 * (int)r.Lines.Get(at + 2))
                {
                    if ((int)r.Lines.Get(at) != PanoramaPasses.LineRoad)
                        continue;
                    bool own = (int)r.Lines.Get(at + 1) == index;
                    int n = (int)r.Lines.Get(at + 2);
                    for (int i = 0; i + 1 < n; i++)
                    {
                        if (((int)r.Lines.Get(at + 5 + 3 * i) & PanoramaPasses.FlagVisible) == 0 || ((int)r.Lines.Get(at + 8 + 3 * i) & PanoramaPasses.FlagVisible) == 0)
                            continue;
                        float2 a = new float2(r.Lines.Get(at + 3 + 3 * i) * r.W / 1000f, r.Lines.Get(at + 4 + 3 * i) * r.PaintH / 1000f);
                        float2 b = new float2(r.Lines.Get(at + 6 + 3 * i) * r.W / 1000f, r.Lines.Get(at + 7 + 3 * i) * r.PaintH / 1000f);
                        bool hit = PosterRules.SegmentInBox(a - c, b - c, hw, hh);
                        if (own)
                            near = math.min(near, PointSegDist(c, new float4(a, b)));
                        if (hit && (plain || !own))
                        {
                            badBox.Add($"{(isTag ? "tag" : "plain label")} #{index} at {c.x:F0},{c.y:F0} over road #{(int)r.Lines.Get(at + 1)}");
                            break;
                        }
                    }
                }
                if (plain && near > hh + 2f * r.Placements.Get(k + 5) + math.max(hw, hh))
                    badBox.Add($"plain label #{index} at {c.x:F0},{c.y:F0} {near:F0} px from its road");
            }
            check(badBox.Count == 0, "PB-names", $"{tag}: a tag on its own road only, never on a junction; the access road's plain label beside its road, off every road ({badBox.Count}{(badBox.Count > 0 ? ": " + string.Join("; ", badBox) : "")})");
        }

        /// <summary>PT-5..PT-8: the scene's poster, no-label poster and screen picture, rendered and checked; the PNGs go to outDir.</summary>
        public static void ExportTests(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
            {
                info("SKIP PT-5..PT-8: no game install found (the export draws with the game's own fonts)");
                return;
            }
            var cases = new (string Name, int Choice, bool Labels, int Sw, int Sh)[]
            {
                ("poster", PosterRules.SizePoster, true, 2560, 1440),
                ("poster-nolabels", PosterRules.SizePoster, false, 2560, 1440),
                ("screen", PosterRules.SizeScreen, true, 2560, 1440),
            };
            // T352f renders: PT_SCREENS="1920x1080,3840x2160" adds the screen picture at those monitor sizes (export-<tag>-screen-<h>.png)
            string extra = Environment.GetEnvironmentVariable("PT_SCREENS");
            if (!string.IsNullOrEmpty(extra))
            {
                var list = new List<(string, int, bool, int, int)>(cases);
                foreach (string s in extra.Split(','))
                {
                    string[] wh = s.Split('x');
                    if (wh.Length == 2 && int.TryParse(wh[0], out int sw) && int.TryParse(wh[1], out int sh))
                        list.Add(($"screen-{sh}", PosterRules.SizeScreen, true, sw, sh));
                }
                cases = list.ToArray();
            }
            foreach (var c in cases)
            {
                string path = Path.Combine(outDir, $"export-{tag}-{c.Name}.png");
                Result r = Render(scene, font, c.Choice, c.Labels, c.Sw, c.Sh, path);
                PosterRules.Lettering lt = PosterRules.LetteringOf(r.PaintH);
                int over = OverLiftEnds(r.Placements, LiftEnds(r.Lines, r.W, r.PaintH), lt.NamePx * 0.15f);
                var crossing = new List<string>();
                int cross = OverLiftLines(r.Placements, LiftSegments(r.Lines, r.W, r.PaintH), lt.PadPx, crossing);
                int wrapped = 0;
                for (int k = 0; k + 8 < r.Placements.Count; k += PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride)
                    if ((int)r.Placements.Get(k) == 0 && r.Placements.Get(k + 8) > 0f)
                        wrapped++;
                var shown = new HashSet<int>();
                var plates = new HashSet<int>();
                for (int k = 0; k + 8 < r.Placements.Count; k += PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride)
                    if ((int)r.Placements.Get(k) == 0 || (int)r.Placements.Get(k) == PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrailPath)   // T352d: along its own line
                        shown.Add((int)r.Placements.Get(k + 1));
                    else if (IsPlate((int)r.Placements.Get(k)))
                        plates.Add((int)r.Placements.Get(k + 1));   // T352f step 5: its number on its line, its name in the legend
                shown.UnionWith(plates);
                var unnamed = new List<string>();
                for (int i = 0; c.Labels && i < scene.Trails.Count; i++)
                    if (!shown.Contains(i))
                        unnamed.Add(scene.Trails[i].Name);
                if (c.Labels)
                {
                    var calls = new List<string>();
                    for (int k = 0; k + 11 < r.Placements.Count; k += PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride)
                        if ((int)r.Placements.Get(k) == 0 && r.Placements.Get(k + 9) >= 0f)
                            calls.Add($"{scene.Trails[(int)r.Placements.Get(k + 1)].Name} at {r.Placements.Get(k + 2):F0},{r.Placements.Get(k + 3):F0}");
                    if (calls.Count > 0)
                        info($"export {tag} {c.Name}: callouts (a leader to the line): {string.Join("; ", calls)}");
                }
                if (unnamed.Count > 0)
                    info($"export {tag} {c.Name}: trail names not shown: {string.Join(", ", unnamed)}");
                info($"export {tag} {c.Name}: {r.W} x {r.H} (painting {r.PaintH}, band {r.BandH}); names placed {r.Placed} ({wrapped} on two lines), dropped {r.Dropped}, missing characters {r.Missing}; main-thread commands (cartouche, band, neatline) {r.MainMs:F2} ms; " +
                     $"managed one thread: painting {r.PaintMs:F0} ms, lettering {r.LetterMs:F0} ms (setup {r.SetupMs:F2} ms), PNG {r.PngMs:F0} ms; painting buffers {r.PaintBytes / (1024f * 1024f):F0} MB; {path}");
                info($"export {tag} {c.Name}: T352f view {r.AzDeg:F0} deg; hidden {r.HiddenShare * 100f:F1} %, low trails {r.LowTrails}, back side {(r.Back != 0 ? "yes" : "no")}; " +
                     $"plates {r.Discs} ({r.Forced} last resort), legend rows {r.LegendRows}, numbered lost {r.Lost}" +
                     (r.Inset != null ? $"; inset {r.Inset.Heading} {r.Inset.Lay.PicW} x {r.Inset.Lay.PicH} at {r.Inset.AzDeg:F0} deg, {r.Inset.Trails} trails {r.Inset.Lifts} lifts, its view hides {r.Inset.HiddenShare * 100f:F1} %, " +
                        $"names {r.Inset.Placed} placed {r.Inset.Dropped} dropped, plates {r.Inset.Discs}, paint {r.Inset.Ms:F0} ms, {r.Inset.PaintBytes / 1048576.0:F0} MB" : ""));
                if (c.Name == "poster")
                    LastPoster = r;   // T352f: BackGate reads it
                if (c.Name == "poster")
                {
                    CartoucheTests(tag, r, check, info);
                    GrainTimeInfo(info);
                }
                byte[] png = File.ReadAllBytes(path);
                byte[] back = Png.DecodeRgb(png, out int pw, out int ph);
                check(Path.GetFullPath(r.Written) == Path.GetFullPath(path) && back != null && pw == r.W && ph == r.H && back.Length == r.W * r.H * 3, "PT-5", $"{tag} {c.Name}: the PNG reads back at {pw} x {ph} ({png.Length / 1024} KB; scanline filters {r.FilterMs:F0} ms)");
                bool same = back != null && back.Length == r.Rgb.Length;
                for (int i = 0; same && i < back.Length; i++)
                    same = back[i] == r.Rgb[i];
                check(same, "PT-9", $"{tag} {c.Name}: PosterPng's file decodes to the canvas byte for byte (filters, zlib, Adler-32, CRC)");
                bool asRef = r.RefPng != null && r.RefPng.Length == png.Length;
                for (int i = 0; asRef && i < png.Length; i++)
                    asRef = png[i] == r.RefPng[i];
                check(asRef, "PT-13", $"{tag} {c.Name}: the streamed writer's file is the 1.1 writer's, byte for byte ({png.Length} bytes)");
                if (c.Labels)
                {
                    check(r.Missing == 0, "PT-6", $"{tag} {c.Name}: every character of the names drawn ({r.Missing} missing)");
                    check(r.Placed >= (scene.Trails.Count + scene.Lifts.Count) / 2, "PT-6", $"{tag} {c.Name}: names placed {r.Placed} of {scene.Trails.Count + scene.Lifts.Count} trails and lifts (+ spots)");
                    check(over == 0, "PT-7", $"{tag} {c.Name}: no name covers a lift end ({over})");
                    var trailWhy = new List<string>();
                    TrailNameChecks(scene, r.Placements, TrailSegments(r.Lines, r.W, r.PaintH), lt, out int trailCovers, out int wrongMark, trailWhy);
                    check(wrongMark == 0, "PT-17", $"{tag} {c.Name}: the line nearest each trail name's mark is the name's own trail ({wrongMark}{(wrongMark > 0 ? ": " + string.Join("; ", trailWhy.FindAll(x => x.StartsWith("PT-17"))) : "")})");
                    check(trailCovers == 0, "PT-18", $"{tag} {c.Name}: no trail name's text box covers another trail's painted line ({trailCovers}{(trailCovers > 0 ? ": " + string.Join("; ", trailWhy.FindAll(x => x.StartsWith("PT-18"))) : "")})");
                    var segList = TrailSegments(r.Lines, r.W, r.PaintH);
                    var unnamedSeg = new List<string>();
                    foreach (int ti in new SortedSet<int>(segList.ConvertAll(x => x.Index)))
                        if (!shown.Contains(ti))
                            unnamedSeg.Add(ti < scene.Trails.Count ? scene.Trails[ti].Name : "#" + ti);
                    check(unnamedSeg.Count == 0, "PT-19", $"{tag} {c.Name}: every trail with a painted line shows its name, on the picture or by its plate in the legend ({unnamedSeg.Count} missing{(unnamedSeg.Count > 0 ? ": " + string.Join(", ", unnamedSeg) : "")}; {scene.Trails.Count} trails, {plates.Count} plates)");
                    NumberChecks(scene, r, segList, shown, plates, $"{tag} {c.Name}", check, info);   // T352f step 5: PB-num
                    var leadWhy = new List<string>();
                    int badLeaders = LeaderChecks(scene, r.Placements, segList, lt, out int callouts, leadWhy);
                    check(badLeaders == 0, "PT-20", $"{tag} {c.Name}: each of the {callouts} callout leaders is at most {PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxEm:F0} name heights long and crosses at most {PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxCross} other trail line(s) ({badLeaders}{(badLeaders > 0 ? ": " + string.Join("; ", leadWhy) : "")})");
                    BaseGate.Labels(scene, AreaPoints.Of(scene), tag, c.Name, r, check, info);   // T353a: PB-summit, PB-peak, PT-18 for the elevations
                    check(cross == 0, "PT-10", $"{tag} {c.Name}: no placed name's text box crosses a visible lift line ({cross}{(cross > 0 ? ": " + string.Join("; ", crossing) : "")})");
                    PathChecks(scene, r, lt, $"{tag} {c.Name}", check, info);   // T352d
                    Places.Gates(scene, tag, c.Name, r, true, check, info);   // T353c: PB-badge, PT-23
                }
                else
                {
                    check(r.Placed == 0, "PT-6", $"{tag} {c.Name}: the clean painting carries no names");
                    Places.Gates(scene, tag, c.Name, r, false, check, info);   // T353c: No labels hides the badges
                }
            }
        }

        /// <summary>T352f step 5, PB-num: a numbered trail never vanishes. Every numbered trail with a visible point of its line shows its name or
        /// its plate (PosterWork OutLost 0); the legend lists exactly the plates; "not shown" (Out[1]) counts no numbered trail; every plate sits on
        /// its own line (its center within a plate's height of a visible point; a last-resort plate clamped into the picture within two). Today's
        /// main drops a numbered trail's name with nothing in its place: Corwen at 1.5 text scale, the large area (fixture-large) at any.</summary>
        public static void NumberChecks(Scene scene, Result r, List<(int Index, float4 Seg)> segs, HashSet<int> shown, HashSet<int> plates, string what,
            Action<bool, string, string> check, Action<string> info)
        {
            var visible = new HashSet<int>();
            for (int at = 0; at + 2 < r.Lines.Count; at += 3 + 3 * (int)r.Lines.Get(at + 2))
                if ((int)r.Lines.Get(at) == PanoramaPasses.LineTrail)
                    for (int q = 0; q < (int)r.Lines.Get(at + 2); q++)
                        if (((int)r.Lines.Get(at + 5 + 3 * q) & PanoramaPasses.FlagVisible) != 0)
                            visible.Add((int)r.Lines.Get(at + 1));
            var lost = new List<string>();
            foreach (int t in visible)
                if (t < scene.Trails.Count && NumberText(scene, t).Length > 0 && !shown.Contains(t))
                    lost.Add(TrailText(scene, t));
            check(lost.Count == 0 && r.Lost == 0, "PB-num", $"{what}: every numbered trail with a visible line shows its name or its plate ({lost.Count} lost{(lost.Count > 0 ? ": " + string.Join(", ", lost) : "")}; lettering says {r.Lost})");
            check(r.LegendRows == plates.Count, "PB-num", $"{what}: the legend lists every plate ({r.LegendRows} rows, {plates.Count} plates, {r.Forced} last resort)");
            int off = 0;
            var offWhich = new List<string>();
            PosterRules.Lettering lt = PosterRules.LetteringOf(r.PaintH);
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
            {
                if (!IsPlate((int)r.Placements.Get(k)))
                    continue;
                int t = (int)r.Placements.Get(k + 1);
                float2 c = new float2(r.Placements.Get(k + 2), r.Placements.Get(k + 3));
                float near = float.MaxValue;
                for (int at = 0; at + 2 < r.Lines.Count; at += 3 + 3 * (int)r.Lines.Get(at + 2))
                    if ((int)r.Lines.Get(at) == PanoramaPasses.LineTrail && (int)r.Lines.Get(at + 1) == t)
                        for (int q = 0; q < (int)r.Lines.Get(at + 2); q++)
                            if (((int)r.Lines.Get(at + 5 + 3 * q) & PanoramaPasses.FlagVisible) != 0)
                                near = math.min(near, math.distance(c, new float2(r.Lines.Get(at + 3 + 3 * q) * r.W / TrailMapRules.MapUnits, r.Lines.Get(at + 4 + 3 * q) * r.PaintH / TrailMapRules.MapUnits)));
                float limit = r.Placements.Get(k + 5) * (r.Placements.Get(k + 8) > 0f ? 2f : 1f);
                if (near > limit)
                {
                    off++;
                    offWhich.Add($"{TrailText(scene, t)} {near:F0} px off");
                }
            }
            check(off == 0, "PB-num", $"{what}: every plate sits on its own line ({off}{(off > 0 ? ": " + string.Join("; ", offWhich) : "")})");
            if (plates.Count > 0)
                info($"{what}: plates {plates.Count} ({r.Forced} last resort): {string.Join(", ", new SortedSet<int>(plates).Select(t => NumberText(scene, t)))}; names not shown (unnumbered) {r.Dropped}");
        }

        /// <summary>FT-1..FT-5: the game's faces read, glyphs drawn, kerning, the ink where the metrics say, the cost per label.</summary>
        public static void FontTests(string outDir, Action<bool, string, string> check, Action<string> info)
        {
            string dir = FontDir();
            if (dir == null)
            {
                info("SKIP FT-1..FT-5: no game install found (set CS2_GAME_DIR); the font checks need the game's own font files");
                return;
            }
            bool ok = LoadFonts(dir, out HItems<byte> font, out PosterFaces faces);
            check(ok, "FT-1", "the game's Overpass Regular and Bold open as TrueType faces");
            check(faces.RegularFallback.Ok != 0 && faces.BoldFallback.Ok != 0, "FT-1", "the Noto Sans fallbacks open");
            if (!ok)
                return;
            info($"FT-1 fonts from the game: {dir}; Overpass upm {faces.Regular.UnitsPerEm}, cap {faces.Regular.CapHeight}, asc {faces.Regular.Ascender}, " +
                 $"desc {faces.Regular.Descender}, kern lookups {faces.Regular.KernCount} / bold {faces.Bold.KernCount}; Noto upm {faces.RegularFallback.UnitsPerEm}");
            int gA = PosterText.GlyphOf(ref font, faces.Regular, 'A'), gV = PosterText.GlyphOf(ref font, faces.Regular, 'V');
            check(gA > 0 && gV > 0 && PosterText.AdvanceFu(ref font, faces.Regular, gA) > 0, "FT-1", "'A' and 'V' have glyphs and advances");
            // FT-2: kerning pulls "AV" together (GPOS pair adjustment)
            int kAV = PosterText.KernFu(ref font, faces.Regular, gA, gV);
            info($"FT-2 kerning A-V: {kAV} font units");
            check(kAV < 0, "FT-2", $"the GPOS kerning of A-V is negative ({kAV})");
            // FT-3: the ink of an "H" fills the cap height between the baseline and the cap line (within a pixel)
            {
                var segs = HFloats.New();
                var pts = HFloats.New();
                var cov = HFloats.New();
                HItems<int> h = Cps("H");
                const float px = 100f;
                int w = 120, hh = 140;
                PosterText.TextSegs(ref font, faces, PosterText.WeightRegular, ref h, 0, 1, px, 0f, new float2(10f, 120f), ref segs, ref pts);
                PosterText.Fill(ref segs, ref cov, w, hh);
                int top = hh, bottom = -1;
                float sum = 0f;
                for (int y = 0; y < hh; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float c = cov.Get(y * w + x);
                        sum += c;
                        if (c > 0.5f)
                        {
                            top = math.min(top, y);
                            bottom = math.max(bottom, y);
                        }
                    }
                float cap = PosterText.CapPx(faces, PosterText.WeightRegular, px);
                info($"FT-3 'H' at 100 px: ink rows {top}..{bottom} (cap {cap:F1} px over the baseline 120), coverage sum {sum:F0}");
                check(bottom >= 118 && bottom <= 120 && math.abs((bottom + 1 - top) - cap) <= 1.5f, "FT-3", $"the H's ink spans the cap height ({bottom + 1 - top} vs {cap:F1})");
            }
            // FT-3b: an outline that crosses the top left corner. Rounding once gave cell -1, a write before the bitmap (HFloats throws on it).
            {
                var segs = HFloats.New();
                var cov = HFloats.New();
                var rnd = new Unity.Mathematics.Random(7);
                int outside = 0;
                for (int i = 0; i < 40000; i++)
                {
                    segs.Clear();
                    segs.Add(rnd.NextFloat(0f, 8f));
                    segs.Add(rnd.NextFloat(-9f, -0.01f));
                    segs.Add(0f);
                    segs.Add(rnd.NextFloat(6e-8f, 2.4e-7f));
                    try
                    {
                        PosterText.Fill(ref segs, ref cov, 8, 2);
                    }
                    catch (IndexOutOfRangeException)
                    {
                        outside++;
                    }
                }
                check(outside == 0, "FT-3b", $"no outline over the top left corner writes outside the bitmap ({outside} of 40000 did)");
            }
            // FT-4: a specimen sheet (names at the export's sizes, with halos, flat and turned) for the eye
            {
                int cw = 1400, ch = 900;
                var canvas = HItems<uint>.New();
                canvas.Resize(cw * ch);
                for (int y = 0; y < ch; y++)
                    for (int x = 0; x < cw; x++)
                    {
                        // a busy backdrop (the halo must carry the text over it)
                        float v = 120f + 80f * math.sin(x * 0.05f) * math.cos(y * 0.07f);
                        canvas.Set(y * cw + x, TrailMapRules.PackRgba(new float3(v * 0.8f, v * 0.9f, v)));
                    }
                var segs = HFloats.New();
                var pts = HFloats.New();
                var cov = HFloats.New();
                var hal = HFloats.New();
                float3 ink = new float3(27, 30, 38), white = new float3(255, 255, 255);
                float y0 = 40f;
                foreach (float px in new[] { 13f, 18f, 24f, 32f, 48f, 72f })
                {
                    DrawLabel(ref canvas, cw, ch, ref font, faces, $"Upper Corwen Glades  {px:F0} px  AV To Wa", PosterText.WeightBold, px,
                        new float2(cw * 0.5f, y0 + px * 0.6f), 0f, ink, white, math.max(1.5f, px * 0.12f), ref segs, ref pts, ref cov, ref hal);
                    y0 += px * 1.6f + 10f;
                }
                DrawLabel(ref canvas, cw, ch, ref font, faces, "Summit 2,345 m (7,694 ft)", PosterText.WeightRegular, 30f, new float2(330f, 720f), -28f,
                    ink, white, 3.5f, ref segs, ref pts, ref cov, ref hal);
                DrawLabel(ref canvas, cw, ch, ref font, faces, "Ålpine Höhe Éclair Smørrebrød", PosterText.WeightRegular, 30f, new float2(950f, 720f), 18f,
                    ink, white, 3.5f, ref segs, ref pts, ref cov, ref hal);
                DrawLabel(ref canvas, cw, ch, ref font, faces, "Ash Flat trail map", PosterText.WeightBold, 54f, new float2(700f, 840f), 0f,
                    new float3(250, 246, 236), new float3(20, 24, 32), 0f, ref segs, ref pts, ref cov, ref hal);
                File.WriteAllBytes(Path.Combine(outDir, "ft-specimen.png"), Png.EncodeRgb(Rgb(canvas, cw * ch), cw, ch));
                info($"FT-4 specimen: {Path.Combine(outDir, "ft-specimen.png")}");
                HItems<int> acc = Cps("Ålpine Höhe Éclair");
                PosterText.Measure(ref font, faces, PosterText.WeightRegular, ref acc, 0, acc.Count, 30f, 0f, out int miss);
                check(miss == 0, "FT-4", $"accented Latin draws from the game's faces ({miss} missing)");
                HItems<int> cjk = Cps("雪山");
                PosterText.Measure(ref font, faces, PosterText.WeightRegular, ref cjk, 0, cjk.Count, 30f, 0f, out int missCjk);
                check(missCjk == 2, "FT-4", $"no other face claims the Chinese letters ({missCjk} of 2 missing)");
            }
            // FT-6: the CFF faces draw names in the game's Chinese, Japanese and Korean: every letter there, its ink inside the em box
            {
                int cw = 1100, ch = 560, row = 0;
                HFloats segs = HFloats.New(), pts = HFloats.New(), cov = HFloats.New(), hal = HFloats.New();
                HItems<uint> canvas = HItems<uint>.New();
                for (int i = 0; i < cw * ch; i++)
                    canvas.Add(0xFFFFFFFF);
                foreach ((string locale, string text) in new[] { ("ja-JP", "白銀の森ゲレンデ 上級コース"), ("ko-KR", "눈꽃 슬로프 중급자 코스"), ("zh-HANS", "雪山滑雪场 高级雪道"), ("zh-HANT", "雪山滑雪場 高級雪道") })
                {
                    string file = PosterRules.ScriptFont(locale, new string[0]);
                    LoadFonts(dir, out HItems<byte> cf, out PosterFaces cfaces, file);
                    HItems<int> cps = Cps(text);
                    PosterText.Measure(ref cf, cfaces, PosterText.WeightBold, ref cps, 0, cps.Count, 60f, 0f, out int miss);
                    check(cfaces.Script.Ok != 0 && miss == 0, "FT-6", $"{file} opens and has every letter of its name ({miss} missing)");
                    int inked = 0, bad = 0;
                    for (int i = 0; i < cps.Count; i++)
                    {
                        int g = PosterText.Resolve(ref cf, cfaces, PosterText.WeightBold, cps.Get(i), out FontFace face);
                        if (g <= 0 || face.Cff <= 0)
                            continue;
                        HFloats sg = HFloats.New(), pt = HFloats.New();
                        PosterText.Outline(ref cf, face, g, PosterText.Upright(1f, default), ref sg, ref pt);
                        float area = 0f, over = 0f;
                        for (int k = 0; k + 4 <= sg.Count; k += 4)
                        {
                            area += 0.5f * (sg.Get(k) * sg.Get(k + 3) - sg.Get(k + 2) * sg.Get(k + 1));
                            over = math.max(over, math.max(math.max(-sg.Get(k), sg.Get(k) - 1000f), math.max(sg.Get(k + 1) - 200f, -sg.Get(k + 1) - 950f)));
                        }
                        inked++;
                        if (math.abs(area) < 20000f || math.abs(area) > 800000f || over > 60f)
                            bad++;
                    }
                    check(inked >= 7 && bad == 0, "FT-6", $"{file}: {inked} letters drawn, {bad} with too little or too much ink or outside their box");
                    DrawLabel(ref canvas, cw, ch, ref cf, cfaces, text, PosterText.WeightBold, 60f, new float2(550f, 80f + 130f * row++), row == 2 ? -4f : 0f,
                        new float3(20, 30, 50), new float3(200, 225, 245), 4f, ref segs, ref pts, ref cov, ref hal);
                }
                File.WriteAllBytes(Path.Combine(outDir, "ft-cjk.png"), Png.EncodeRgb(Rgb(canvas, cw * ch), cw, ch));
                check(PosterRules.ScriptFont("en-US", new[] { "Main Street", "눈꽃" }).Contains("KR") && PosterRules.ScriptFont("de-DE", new[] { "雪山", "ゲレンデ" }).Contains("JP") &&
                      PosterRules.ScriptFont("fr-FR", new[] { "雪山" }).Contains("SC") && PosterRules.ScriptFont("en-US", new[] { "Éclair" }) == "", "FT-6", "a city's own names pick the face in any language");
            }
            // FT-5: the cost of a label (outline + fill + halo + blit), managed one thread; Burst in the game is faster
            {
                int cw = 4096, ch = 1024;
                var canvas = HItems<uint>.New();
                canvas.Resize(cw * ch);
                var segs = HFloats.New();
                var pts = HFloats.New();
                var cov = HFloats.New();
                var hal = HFloats.New();
                var sw = Stopwatch.StartNew();
                const int n = 60;
                for (int i = 0; i < n; i++)
                    DrawLabel(ref canvas, cw, ch, ref font, faces, "Upper Corwen Glades", PosterText.WeightBold, 34f, new float2(200f + (i % 10) * 380f, 100f + (i / 10) * 140f),
                        (i % 7) * 6f - 18f, new float3(27, 30, 38), new float3(255, 255, 255), 4f, ref segs, ref pts, ref cov, ref hal);
                double ms = sw.Elapsed.TotalMilliseconds / n;
                info($"FT-5 one poster label (34 px, halo 4 px, turned): {ms:F2} ms managed one thread");
                check(ms < 20.0, "FT-5", $"a poster label costs under 20 ms managed ({ms:F2})");
            }
        }
    }
}
