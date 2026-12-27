// tests/ResortBatch/HazardCloudTests.cs - 1.1 T357: the avalanche powder cloud's plan (AvalancheCloudRules, pure) and its source gates.
//   AV-C1  Point count: 1 + ceil(L / 80 m), clamped to [3, 6]; no path (L < 1 m) = no points.
//   AV-C2  Stagger 2-10 s (L / 30 m/s, r21), life 5 s at the start zone rising to 9-15 s (5 + L / 40 m) at the runout end, in simulation
//          frames (60 a second); a set lives at most 25 s.
//   AV-C3  The points run downhill: the first at the path's start (the start zone), the last at its end (the runout end), evenly spaced by
//          plan length, delays rising from 0 to the stagger; each faces down its segment.
//   AV-C4  One rumble, on the middle point, deeper for a larger slide.  AV-C5  Admit order: options, readiness, path, the trail's live set, the frame cap, the live cap.
//   AV-C6  Options off: either "Mountain hazards" or "Avalanches" off = no cloud, whatever else holds.
//   AV-C7  The budget: MaxLiveSets x MaxPoints fits the cloud prefab's own VFX cap (CloudMaxCount): no instance is dropped silently.
//   AV-C8  Source gate: the owner archetype carries EffectInstance (never saved) and none of Object / Static / EditorContainer / CullingInfo
//          / Owner; Slide asks for the cloud once, through the try/catch helper (a cloud error never breaks a slide); the system is
//          registered after SkiHazardSystem.
//   AV-C9  r21 source gate: the slide look's partial (SkiHazardSystem.Look.cs) is a look only: it writes no component, makes no entity,
//          closes no lift, destroys no building, notes no ledger event; the controlled release reads the trail's occupancy before it
//          releases, is gated by "Avalanches" and not by the city's Natural disasters; the pass calls it once.
//   AV-C10 r21 source gate: the ribbon system (both files) never calls Mesh.RecalculateTangents / RecalculateBounds / RecalculateNormals
//          (test slot 14: 5.2 ms of the main thread on Corwen's cold load); every mesh takes its tangents from MeshFrameJob. The slide's
//          objects are no entities (nothing can reach a save).
//   AV-C14 Large slides: points, gaps, live cap, sight.  AV-C15 A slow city: one pace for the cloud, the bed, the pile and the graph; a look only.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class HazardCloudTests
    {
        private const string Tag = "hazard-cloud/";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Points();
            Timing();
            Downhill();
            Rumble();
            AdmitOrder();
            OptionsOff();
            Budget();
            BigSlides();
            SlowCity();
            Source();
            ControlPath();
            FallLineCloud();
            CloudWind();
            LookSource();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static float3[] Line(float lengthM) => new[] { new float3(0f, 1000f, 0f), new float3(0f, 1000f - lengthM * 0.5f, lengthM) };

        private static void Points()
        {
            Check(AvalancheCloudRules.PointCount(50f) == 3, "AV-C1", "a 50 m path does not get the minimum 3 points");
            Check(AvalancheCloudRules.PointCount(200f) == 4, "AV-C1", "a 200 m path does not get 1 + ceil(200 / 80) = 4 points");
            Check(AvalancheCloudRules.PointCount(320f) == 5, "AV-C1", "a 320 m path does not get 5 points");
            Check(AvalancheCloudRules.PointCount(2000f) == 6, "AV-C1", "a 2 km path does not get the maximum 6 points");
            Check(AvalancheCloudRules.PointCount(float.NaN) == 3, "AV-C1", "a NaN length does not fall back to 3 points");
            Check(AvalancheCloudRules.Plan(Line(0.5f)).Length == 0, "AV-C1", "a 0.5 m path plans points");
            Check(AvalancheCloudRules.Plan(null).Length == 0, "AV-C1", "no path plans points");
            Check(AvalancheCloudRules.Plan(new[] { new float3(5f, 0f, 5f) }).Length == 0, "AV-C1", "a one-point path plans points");
            Check(AvalancheCloudRules.Plan(Line(400f)).Length == 6, "AV-C1", "a 400 m path does not plan 6 points");
        }

        private static void Timing()
        {
            // r21: the front runs at 30 m/s (2-10 s); the start zone's point burns 5 s, the runout end's 9-15 s, the others in between
            Check(AvalancheCloudRules.StaggerS(30f) == 2f, "AV-C2", "a short path does not stagger the minimum 2 s");
            Check(Math.Abs(AvalancheCloudRules.StaggerS(240f) - 8f) < 1e-4, "AV-C2", "a 240 m path does not stagger 8 s (30 m/s)");
            Check(AvalancheCloudRules.StaggerS(1000f) == 10f, "AV-C2", "a long path does not stagger the maximum 10 s");
            Check(AvalancheCloudRules.LifeS(0f) == 9f, "AV-C2", "no path does not burn the minimum 9 s at its runout end");
            Check(Math.Abs(AvalancheCloudRules.LifeS(200f) - 10f) < 1e-4, "AV-C2", "a 200 m path does not burn 10 s at its runout end");
            Check(AvalancheCloudRules.LifeS(2000f) == 15f, "AV-C2", "a long path does not burn the maximum 15 s at its runout end");
            Check(AvalancheCloudRules.LifeAt(240f, 0f) == AvalancheCloudRules.LifeTopS && Math.Abs(AvalancheCloudRules.LifeAt(240f, 1f) - AvalancheCloudRules.LifeS(240f)) < 1e-4,
                  "AV-C2", "the life does not run from LifeTopS at the start zone to LifeS at the runout end");
            CloudPoint[] p = AvalancheCloudRules.Plan(Line(240f));
            Check(p.Length > 0 && p[p.Length - 1].DelayFrames == 480, "AV-C2", "the last point of a 240 m path does not start 480 frames (8 s) in");
            bool rising = p.Length > 1 && p[0].LifeFrames == 300 && p[p.Length - 1].LifeFrames == (int)Math.Round(AvalancheCloudRules.LifeS(240f) * AvalancheCloudRules.FramesPerSecond);
            int longest = 0;
            for (int i = 0; i < p.Length; i++)
            {
                rising &= i == 0 || p[i].LifeFrames >= p[i - 1].LifeFrames;
                longest = Math.Max(longest, p[i].DelayFrames + p[i].LifeFrames);
            }
            Check(rising, "AV-C2", "the points do not burn longer toward the runout (5 s at the start zone, LifeS at the end)");
            Check(longest <= (int)((AvalancheCloudRules.StaggerMaxS + AvalancheCloudRules.LifeMaxS) * AvalancheCloudRules.FramesPerSecond) &&
                  AvalancheCloudRules.MaxLiveSets * AvalancheCloudRules.MaxPoints <= AvalancheCloudRules.CloudMaxCount,
                  "AV-C2", "a set outlives 25 s or the live sets pass the effect's instance cap");
        }

        private static void Downhill()
        {
            var path = new[] { new float3(0f, 900f, 0f), new float3(0f, 850f, 100f), new float3(100f, 800f, 100f) };
            CloudPoint[] p = AvalancheCloudRules.Plan(path);
            Check(p.Length == 4, "AV-C3", $"a 200 m bent path plans {p.Length} points (want 4)");
            if (p.Length != 4)
                return;
            Check(math.distance(p[0].Position, path[0]) < 1e-3f, "AV-C3", "the first point is not at the start zone");
            Check(math.distance(p[3].Position, path[2]) < 1e-3f, "AV-C3", "the last point is not at the runout end");
            Check(math.distance(p[1].Position, new float3(0f, 900f - 100f / 3f, 200f / 3f)) < 1e-2f, "AV-C3",
                  "the second point is not at a third of the plan length with its height interpolated");
            bool rising = true;
            for (int i = 1; i < p.Length; i++)
                rising &= p[i].DelayFrames > p[i - 1].DelayFrames;
            Check(p[0].DelayFrames == 0 && rising, "AV-C3", "the delays do not rise from 0 down the path");
            Check(Math.Abs(p[0].YawRad) < 1e-4, "AV-C3", "a point on a +z segment does not face yaw 0");
            Check(Math.Abs(p[3].YawRad - Math.PI / 2) < 1e-4, "AV-C3", "a point on a +x segment does not face yaw pi/2");
        }

        private static void Rumble()
        {
            foreach (float l in new[] { 50f, 200f, 320f, 2000f })
            {
                CloudPoint[] p = AvalancheCloudRules.Plan(Line(l));
                int n = 0, at = -1;
                for (int i = 0; i < p.Length; i++)
                    if (p[i].Rumble)
                    {
                        n++;
                        at = i;
                    }
                Check(n == 1 && at == p.Length / 2, "AV-C4", $"a {l} m path has {n} rumble point(s) at {at} (want 1 at {p.Length / 2})");
            }
            for (byte size = 1; size < 5; size++)
                Check(AvalancheCloudRules.RumblePitch(size) > AvalancheCloudRules.RumblePitch((byte)(size + 1)), "AV-C4", $"size {size + 1} is not deeper than size {size}");
            Check(AvalancheCloudRules.RumblePitch(3) == 1f && AvalancheCloudRules.RumblePitch(0) <= 1.15f && AvalancheCloudRules.RumblePitch(255) >= 0.85f, "AV-C4", "the rumble's pitch");
        }

        private static CloudAdmit A(bool on = true, bool av = true, bool ready = true, float l = 200f, bool live = false, int frame = 0, int sets = 0) =>
            AvalancheCloudRules.Admit(on, av, ready, l, live, frame, sets);

        private static void AdmitOrder()
        {
            Check(A() == CloudAdmit.Yes, "AV-C5", "every gate open does not admit");
            Check(A(ready: false, l: 0f, live: true, frame: 9, sets: 9) == CloudAdmit.NotReady, "AV-C5", "readiness is not checked before the path");
            Check(A(l: 0f, live: true, frame: 9, sets: 9) == CloudAdmit.NoPath, "AV-C5", "the path is not checked before the live trail");
            Check(A(l: float.NaN) == CloudAdmit.NoPath, "AV-C5", "a NaN path admits");
            Check(A(live: true, frame: 9, sets: 9) == CloudAdmit.TrailLive, "AV-C5", "a trail with a burning cloud gets a second one");
            Check(A(frame: AvalancheCloudRules.MaxSetsPerFrame, sets: 9) == CloudAdmit.FrameCap, "AV-C5", "the frame cap does not hold");
            Check(A(frame: AvalancheCloudRules.MaxSetsPerFrame - 1) == CloudAdmit.Yes, "AV-C5", "the frame cap holds one too early");
            Check(A(sets: AvalancheCloudRules.MaxLiveSets) == CloudAdmit.LiveCap, "AV-C5", "the live cap does not hold");
            Check(A(sets: AvalancheCloudRules.MaxLiveSets - 1) == CloudAdmit.Yes, "AV-C5", "the live cap holds one too early");
        }

        private static void OptionsOff()
        {
            Check(A(on: false) == CloudAdmit.OptionsOff, "AV-C6", "Mountain hazards off still makes a cloud");
            Check(A(av: false) == CloudAdmit.OptionsOff, "AV-C6", "Avalanches off still makes a cloud");
            Check(A(on: false, av: false, ready: false, l: 0f, live: true, frame: 9, sets: 9) == CloudAdmit.OptionsOff, "AV-C6",
                  "the options are not the first gate");
        }

        private static void Budget()
        {
            Check(AvalancheCloudRules.MaxLiveSets * AvalancheCloudRules.MaxPoints <= AvalancheCloudRules.CloudMaxCount, "AV-C7",
                  "MaxLiveSets x MaxPoints exceeds the cloud prefab's VFX cap: VFXSystem drops the extra instances silently");
            // r16 (test slot 10 look test, the owner's pick): one graph, the white WaterVaporHugeVFX at the scale slot 10 photographed
            Check(AvalancheCloudRules.Graph == "WaterVaporHugeVFX" && AvalancheCloudRules.BaseScale == 0.6f, "AV-C7",
                  "the cloud is not WaterVaporHugeVFX at base scale 0.6 (the slot 10 pick)");
            string assetSrc = File.ReadAllText(Path.Combine(SystemsDir, "AvalancheCloudAsset.cs"));
            Check(!assetSrc.Contains("BuildingCollapseVFX") && !assetSrc.Contains("DustcloudVFX") &&
                  !File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs")).Contains("GraphOverride"), "AV-C7",
                  "a removed cloud graph or the graph A/B is back");
        }

        /// <summary>The points alive at the busiest frame of one set, and that frame.</summary>
        private static int MostAlive(CloudPoint[] pts)
        {
            int most = 0;
            foreach (CloudPoint at in pts)
            {
                int n = 0;
                foreach (CloudPoint p in pts)
                    if (p.DelayFrames <= at.DelayFrames && at.DelayFrames < p.DelayFrames + p.LifeFrames)
                        n++;
                most = Math.Max(most, n);
            }
            return most;
        }

        // RenderingUtils.CalculateLodLimit / CalculateLod and SearchSystem.GetBounds (1.7.0f1): the farthest whole meter a point of this
        // size still shows at, on a camera whose cotangent of half the view angle is cot
        private static int ShowsTo(float sizeM, float lodSetting, float cot, float zoom)
        {
            float lod = lodSetting * (1f - 1f / (2f + 0.01f * zoom)), f = lod * 540f * cot;
            float size = Math.Max(1f, sizeM), a = size * size, b;
            int limit = (255 - (BitConverter.SingleToInt32Bits(a * a * a) >> 23)) & 0xFF, d = 1;
            for (; d < 100000; d++)
            {
                b = d * (float)d / (f * f);
                if (((255 - (BitConverter.SingleToInt32Bits(b * b * b) >> 23)) & 0xFF) < limit)
                    break;
            }
            return d - 1;
        }

        private static void BigSlides()
        {
            for (byte size = 1; size <= 5; size++)
            {
                // the longest slide of the size, on a 35 degree slope
                float l = AvalancheSizeRules.PathM(size), w = AvalancheCloudRules.BigWidthM(size, AvalancheSizeRules.HalfWidthM(size, l));
                var path = new[] { new float3(0f, 2000f, 0f), new float3(0f, 2000f - 0.7f * l, l) };
                CloudPoint[] before = AvalancheCloudRules.Plan(path), now = AvalancheCloudRules.Plan(path, w);
                float gap = 0f;
                for (int i = 1; i < now.Length; i++)
                    gap = Math.Max(gap, math.distance(now[i].Position, now[i - 1].Position) - AvalancheCloudRules.CloudWidthM);
                Console.WriteLine($"  cloud size {size}: {l:F0} m, points {before.Length} -> {now.Length}, most alive {MostAlive(before)} -> {MostAlive(now)}, widest gap {gap:F0} m");
                if (size < AvalancheSizeRules.Large)
                {
                    Check(w == 0f && now.Length == before.Length, "AV-C14", $"a size {size} slide's cloud changed");
                    continue;
                }
                Check(now.Length > before.Length && now.Length <= AvalancheCloudRules.MaxBigPoints, "AV-C14", $"a size {size} slide has {now.Length} points");
                Check(gap <= AvalancheCloudRules.CloudWidthM, "AV-C14", $"a size {size} cloud has a gap of {gap:F0} m, wider than a cloud");
                Check(now[now.Length - 1].DelayFrames == before[before.Length - 1].DelayFrames, "AV-C14", "the large cloud's front runs at another pace: the bed and the pile follow StaggerS");
                // A camera that shows the whole slide on 60 % of the picture's height; the far end is half a slide farther away. The view angle cancels out but for that half.
                float whole = math.distance(path[0], path[1]);
                foreach (float cot in new[] { 1.732f, 2.747f })   // 60 and 40 degrees
                    foreach (float setting in new[] { 0.35f, 0.5f, 0.7f, 1f })
                    {
                        float need = whole / 1.2f * cot + 0.5f * whole;
                        int to = ShowsTo(AvalancheCloudRules.BigReachM, setting, cot, need);
                        Check(to >= need, "AV-C14", $"at the level of detail {setting} a size {size} cloud shows to {to} m; the whole slide needs {need:F0} m");
                    }
            }
            Check(ShowsTo(0f, 0.7f, 1.732f, 600f) < 700, "AV-C14", "fault fixture: a point of 1 m shows from where the whole slide does");
            Check(AvalancheCloudRules.BigPointCount(300f, 0f) == AvalancheCloudRules.PointCount(300f) && AvalancheCloudRules.BigPointCount(5000f, 90f) == AvalancheCloudRules.MaxBigPoints &&
                  AvalancheCloudRules.BigPointCount(200f, 90f) >= AvalancheCloudRules.PointCount(200f), "AV-C14", "the point count of a large slide leaves its bounds");
            Check(AvalancheCloudRules.MaxBigPoints + (AvalancheCloudRules.MaxLiveSets - 1) * AvalancheCloudRules.MaxPoints + AvalancheCloudRules.MaxLiveSets <= AvalancheCloudRules.CloudMaxCount, "AV-C14",
                  "one large cloud, the other live clouds and a cannon's puff in each exceed the VFX cap: VFXSystem drops the extra instances silently");
            string sys = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs"))), asset = Code(File.ReadAllText(Path.Combine(SystemsDir, "AvalancheCloudAsset.cs")));
            Check(sys.Contains("BigLive() ? 0f : bigM"), "AV-C14", "a second large cloud does not take the plain point count");
            string step = Body(sys, "private void Step(");
            int reach = step == null ? -1 : step.IndexOf("Reach(set.ReachM)", StringComparison.Ordinal);
            Check(reach >= 0 && reach < step.IndexOf("Spawn(", StringComparison.Ordinal), "AV-C14", "the reach is not set before the point is made");
            Check(asset.Contains("m_SourceSize = new float3(sizeM)") && !asset.Contains("AudioSourceData"), "AV-C14", "the reach is gone, or the cloud's effect became a sound");
        }

        private static void SlowCity()
        {
            // the pace: what smoothSpeed and the selected speed give
            foreach ((float smooth, float selected, float want, string what) in new[]
                     {
                         (1f, 1f, 1f, "a fast computer"), (0.95f, 1f, 1f, "a computer just under the normal speed"), (0.23f, 1f, 0.23f, "14 frames a second"),
                         (3f, 3f, 1f, "speed 3"), (8f, 8f, 1f, "speed 8"), (0.23f, 3f, 0.23f, "speed 3 in a city that manages 14 frames a second"),
                         (0f, 0f, 1f, "a release while paused"), (0f, 1f, 1f, "the first frame after a pause"), (0.05f, 1f, 0.2f, "a crawl"),
                         (0.5f, 0.5f, 1f, "a slow motion the player picked"), (0.1f, 0.5f, 0.2f, "a slow motion in a slow city"), (float.NaN, 1f, 1f, "no reading"),
                     })
                Check(Math.Abs(AvalancheCloudRules.Pace(smooth, selected) - want) < 1e-4f, "AV-C15", $"{what}: pace {AvalancheCloudRules.Pace(smooth, selected)}, want {want}");
            // the front keeps the story's time at every pace (the bed and the pile: tests/TrailBatch/SlideStory.cs)
            foreach (float pace in new[] { 1f, 0.5f, 0.23f, 0.2f })
            {
                CloudPoint[] p = AvalancheCloudRules.Plan(Line(830f), 90f, pace);
                float last = AvalancheCloudRules.StoryS(p[p.Length - 1].DelayFrames, pace);
                Check(Math.Abs(last - AvalancheCloudRules.StaggerS(830f)) < 0.1f && p[0].LifeFrames > 0, "AV-C15", $"at pace {pace} the cloud's front leaves the bed and the pile");
            }
            // a look only: which files of the mod know the pace, and that nothing of it is saved
            var may = new System.Collections.Generic.HashSet<string> { "AvalancheCloudRules.cs", "SkiAvalancheCloudSystem.cs", "SkiAvalancheCloudWindSystem.cs",
                                                                       "SkiHazardSystem.Look.cs", "SkiHazardSystem.Slide.cs", "SkiHazardSystem.Path.cs",
                                                                       "SkiHazardSystem.MapSlide.cs", "SkiMapSlideSystem.cs",
                                                                       "SlideTreeSystem.cs" };   // the moment a tree breaks; which trees do never reads it (SlideTreeRules)
            foreach (string file in Directory.GetFiles("mod/SkiResortMod", "*.cs", SearchOption.AllDirectories))
            {
                string code = Code(File.ReadAllText(file)), name = Path.GetFileName(file);
                if (code.Contains("m_LookPace") || code.Contains("PaceOf()") || code.Contains("SlidePace") || code.Contains("GraphPace") || code.Contains("StoryS(") || code.Contains("host.Pace"))
                    Check(may.Contains(name), "AV-C15", name + " reads a slide's pace: closures, damage and debris keep the simulation clock");
                if (code.Contains("FrontAt("))
                    Check(name == "SkiHazardSystem.Look.cs" || name == "TrailRibbonSystem.Deck.cs", "AV-C15", name + " waits for the slide's front: only the drawn snow on a bridge deck may");
            }
            string slide = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Slide.cs"))), path = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Path.cs"))),
                   look = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"))), wind = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudWindSystem.cs"))),
                   sys = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs")));
            Check(Count(slide, "m_LookPace") == 3 && slide.Contains("BreakTrees(NameOf(trail), m.Snow, m.Path, m.Slide.LengthM, m.HalfWidthM, size, now, m_LookPace[trail], m_OwnBlast ? Entity.Null : m.Gate, trail);") && slide.Contains("m_LookPace[trail] = PaceOf();") && (Body(slide, "private void Cloud(") ?? "").Contains("m_LookPace[trail]"),
                  "AV-C15", "the slide file uses the pace for more than its note, the cloud and the moment the trees break");
            string map = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiMapSlideSystem.cs"))), run = Body(map, "private void Run(") ?? "Pace";
            Check(Count(map, "host.Pace") == 2 && Count(map, "live.Pace = host.Pace;") == 2 && Count(map, "Pace") == 7 && !run.Contains("Pace"), "AV-C15", "a map slide uses the pace for more than its look");
            Check(Count(path, "m_LookPace") == 1 && path.Contains("m_LookPace[c.Trail] = PaceOf();"), "AV-C15", "the path file uses the pace for more than its note");
            Check(Count(look, "StoryS(") == 2 && (Body(look, "private static bool Stage(") ?? "").Contains("StoryS(frames, pace)") && (Body(look, "internal static bool FrontAt(") ?? "").Contains("StoryS(frames, ") && (Body(look, "private void ResetLook(") ?? "").Contains("m_LookPace.Clear()"),
                  "AV-C15", "the pace is read outside the look's stage, or a load keeps it (a loaded slide shows its final state)");
            Check(wind.Contains("m_Vfx.playRate /= cloud.GraphPace"), "AV-C15", "the graph does not take the clouds' pace: in a slow city the puffs end before they grow");
            Check(Count(sys, "GraphPace = ") == 2 && sys.Contains("m_Sets.Count > 0 ? GraphPace : AvalancheCloudRules.Pace(") && sys.Contains("m_Sets.Count > 0 ? GraphPace : pace"),
                  "AV-C15", "a new cloud changes the pace of one that burns");
        }

        private static void LookSource()
        {
            string lookPath = Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"), passPath = Path.Combine(SystemsDir, "SkiHazardSystem.cs");
            string ribPath = Path.Combine(SystemsDir, "TrailRibbonSystem.cs"), ribSlidePath = Path.Combine(SystemsDir, "TrailRibbonSystem.Slide.cs");
            if (!Check(File.Exists(lookPath) && File.Exists(passPath) && File.Exists(ribPath) && File.Exists(ribSlidePath), "AV-C9", "missing a slide look source file (run from the repo root)"))
                return;
            string look = Code(File.ReadAllText(lookPath));
            foreach (string no in new[] { "SetComponentData", "AddComponent", "RemoveComponent", "CreateEntity", "DestroyEntity", "CloseLiftForDebris", "DestroyBuilding", "NoteHazardEvent",
                                          "SetReason(", "RoadDebrisFor", "WithDebris(", "Published(" })
                Check(Count(look, no) == 0, "AV-C9", "the slide look's partial calls " + no.TrimEnd('(') + ": it must stay a look only");
            string step = Body(look, "private void ControlStep(");
            int occupancy = step == null ? -1 : step.IndexOf("m_Carriers.CarriersOn(trail) != 0", StringComparison.Ordinal);
            int release = step == null ? -1 : step.IndexOf("m_ControlLook[trail] = new ControlLook", StringComparison.Ordinal);
            Check(occupancy >= 0 && release > occupancy, "AV-C9", "the controlled release does not read the trail's occupancy before it releases (never with people)");
            Check(step != null && step.Contains("SkiResortSettings.AvalanchesOn") && !look.Contains("NaturalDisastersOn"), "AV-C9",
                  "the controlled release is not gated by \"Avalanches\", or it reads the city's Natural disasters (it must not: the patrol's work harms nothing)");
            Check(Count(Code(File.ReadAllText(passPath)), "ControlStep(trail, m, now, hourOfDay, dayKey)") == 1, "AV-C9", "the hazard pass does not call ControlStep exactly once");
            string rib = Code(File.ReadAllText(ribPath)), ribSlide = Code(File.ReadAllText(ribSlidePath));
            foreach (string no in new[] { "RecalculateTangents", "RecalculateBounds", "RecalculateNormals" })
                Check(Count(rib, no) == 0 && Count(ribSlide, no) == 0, "AV-C10", "the ribbon system calls Mesh." + no + " (a main-thread cost per triangle: MeshFrameJob does it on a worker)");
            Check(Count(rib, "mesh.SetTangents(p.Tan, 0, n)") == 1 && Count(ribSlide, "mesh.SetTangents(m.Tan, 0, n)") == 1 && Count(rib, "new MeshFrameJob") == 1 &&
                  Count(ribSlide, "new MeshFrameJob") == 1, "AV-C10", "a ribbon or relief mesh does not take its tangents from MeshFrameJob");
            Check(Count(ribSlide, "EntityManager.") == 0 && Count(ribSlide, "CreateEntity") == 0, "AV-C10", "the slide's objects touch the EntityManager: they must stay plain GameObjects (never saved)");
        }

        private static void Source()
        {
            string sysPath = Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs");
            string slidePath = Path.Combine(SystemsDir, "SkiHazardSystem.Slide.cs");
            if (!Check(File.Exists(sysPath) && File.Exists(slidePath), "AV-C8", "missing " + sysPath + " or " + slidePath + " (run from the repo root)"))
                return;
            string sys = Code(File.ReadAllText(sysPath));
            int at = sys.IndexOf("EntityManager.CreateArchetype(", StringComparison.Ordinal);
            int end = at < 0 ? -1 : sys.IndexOf(");", at, StringComparison.Ordinal);
            string arch = at >= 0 && end > at ? sys.Substring(at, end - at) : "";
            Check(arch.Contains("Game.Effects.EffectInstance"), "AV-C8", "the cloud owner archetype has no EffectInstance: it would be saved");
            foreach (string no in new[] { "Game.Objects.Object>", "Static>", "EditorContainer", "CullingInfo", "Owner>" })
                Check(!arch.Contains(no), "AV-C8", "the cloud owner archetype carries " + no.TrimEnd('>'));
            Check(Count(sys, "CreateArchetype(") == 1 && Count(sys, "AddComponentData") == 0, "AV-C8", "the cloud system makes owners another way");
            string slide = Code(File.ReadAllText(slidePath));
            Check(Count(slide, "SkiAvalancheCloudSystem.Current") == 1, "AV-C8", "the slide asks for a cloud other than once");
            string body = Body(slide, "private void Cloud(");
            Check(body != null && body.Contains("try") && body.Contains("catch (Exception"), "AV-C8", "the cloud request is not wrapped in try/catch");
            string slideBody = Body(slide, "private bool Slide(");
            Check(slideBody != null && Count(slideBody, "Cloud(trail, m)") == 1, "AV-C8", "Slide does not call Cloud(trail, m) exactly once");
            string modCs = File.Exists("mod/SkiResortMod/Mod.cs") ? File.ReadAllText("mod/SkiResortMod/Mod.cs") : "";
            Check(modCs.Contains("UpdateAfter<SkiAvalancheCloudSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation)"), "AV-C8",
                  "SkiAvalancheCloudSystem is not registered after SkiHazardSystem in GameSimulation");
        }

        private static string Body(string code, string signature)
        {
            int at = code.IndexOf(signature, StringComparison.Ordinal);
            int open = at < 0 ? -1 : code.IndexOf('{', at);
            if (open < 0)
                return null;
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}' && --depth == 0)
                    return code.Substring(open, i - open + 1);
            }
            return null;
        }

        private static string Code(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (string line in text.Split('\n'))
            {
                int c = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(c >= 0 ? line.Substring(0, c) : line).Append('\n');
            }
            return sb.ToString();
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        private static float2 SpineAt(float2[] pos, float d)
        {
            for (int k = 0; k + 1 < pos.Length; k++)
            {
                float len = math.length(pos[k + 1] - pos[k]);
                if (d <= len || k + 2 == pos.Length)
                    return math.lerp(pos[k], pos[k + 1], math.saturate(d / len));
                d -= len;
            }
            return pos[pos.Length - 1];
        }

        /// <summary>AV-C11: the controlled cloud path runs ON the spine, downhill, for at least the runout; a path that starts at an off-spine point is rejected.</summary>
        private static void ControlPath()
        {
            const string W = "AV-C11";
            // A bent spine: 200 m south, then 250 m south-east; 450 m, falling 1 m per 3 m.
            float2[] spine = { new float2(0f, 0f), new float2(0f, -200f), new float2(177f, -377f) };
            float total = 200f + math.length(spine[2] - spine[1]);
            float zoneFrom = 120f, from = 282f, to = from + 45f;
            float[] arcs = AvalancheCloudRules.ControlPathArcs(zoneFrom, from, to, 20f);
            var pts = new float2[arcs.Length];
            var ys = new float[arcs.Length];
            for (int i = 0; i < arcs.Length; i++)
            {
                pts[i] = SpineAt(spine, arcs[i]);
                ys[i] = 900f - arcs[i] / 3f;
            }
            bool rising = true;
            for (int i = 1; i < arcs.Length; i++)
                rising &= arcs[i] > arcs[i - 1];
            Check(arcs.Length >= 3 && arcs[0] == zoneFrom && arcs[arcs.Length - 1] == to && rising, W, "the arcs start at the zone's top, end at the runout end, rise");
            Check(AvalancheCloudRules.PathFollowsSpine(pts, ys, spine, AvalancheCloudRules.ControlPathToleranceM, AvalancheCloudRules.ControlRiseToleranceM)
                  && arcs[arcs.Length - 1] - arcs[0] >= 45f && total > to, W, "the new path is within 3 m of the spine, rising in arc, not rising in height, at least the runout long");
            // Fault fixture: a start point 30 m off the spine, then the stretch (a sideways chord).
            var old = new float2[3] { pts[0] + new float2(30f, 0f), SpineAt(spine, 282f), SpineAt(spine, 297f) };
            var oldY = new[] { 900f - 40f, 900f - 94f, 900f - 99f };
            Check(!AvalancheCloudRules.PathFollowsSpine(old, oldY, spine, AvalancheCloudRules.ControlPathToleranceM, AvalancheCloudRules.ControlRiseToleranceM), W,
                "FAULT FIXTURE: the sideways path (start point off the spine) must be rejected");
            // A path that climbs is cut before the rise; a zone below the stretch starts at the stretch.
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 10f, 9f, 8f, 12f, 7f }, 1f) == 3 && AvalancheCloudRules.KeepWhileDownhill(new[] { 10f, 14f, 8f }, 1f) == 2
                  && AvalancheCloudRules.KeepWhileDownhill(new[] { 10f, 9.5f, 9.8f }, 1f) == 3, W, "a rising point ends the path (at least 2 points); noise under 1 m stays");
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 30f, 20f, 23f, 18f, 8f }, 1f, 20f) == 5, W, "a 3 m rise with lower ground 20 m on ends the path (the cloud must pass a small bump)");
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 30f, 20f, 22f, 21f, 19f, 5f }, 1f, 20f) == 2, W, "a bump whose lower ground lies 40 m past its top does not end the path");
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 30f, 20f, 25f, 18f, 8f }, 1f, 20f) == 2, W, "a 5 m rise passes as a bump");
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 30f, 20f, 23f, 18f, 21f, 16f, 10f }, 1f, 20f) == 7, W, "a second small bump ends the path");
            Check(AvalancheCloudRules.KeepWhileDownhill(new[] { 30f, 20f, 10f, 13f }, 1f, 20f) == 3, W, "a path ends on top of a bump with no lower ground after it");
            Check(AvalancheCloudRules.CloudToM(100f, 160f, 900f) == 250f && AvalancheCloudRules.CloudToM(100f, 160f, 210f) == 210f && AvalancheCloudRules.CloudToM(100f, 400f, 900f) == 400f
                  && AvalancheCloudRules.CloudToM(100f, 160f, 150f) == 160f, W, "a short path is not extended to CloudPathM (or past the trail's end), or a long one changes");
            Check(A(l: AvalancheCloudRules.MinCloudM - 0.1f) == CloudAdmit.NoPath && A(l: AvalancheCloudRules.MinCloudM) == CloudAdmit.Yes, W, "a path under MinCloudM still gets a cloud");
            float[] below = AvalancheCloudRules.ControlPathArcs(300f, 282f, 297f, 20f);
            Check(below.Length == 2 && below[0] == 282f && below[1] == 297f && AvalancheCloudRules.ControlPathArcs(100f, 50f, 50f, 20f).Length == 0, W,
                "a zone top below the stretch starts at the stretch; an empty run gives no path");
            // Source gate: the cloud runs on the slide's own path (AvalancheSlabTests AV-L5)
            string look = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Path.cs"));
            int at = look.IndexOf("private float3[] CloudPath(", StringComparison.Ordinal);
            string body = at < 0 ? "" : look.Substring(at, Math.Min(1900, look.Length - at));
            Check(at >= 0 && body.Contains("KeepWhileDownhill") && body.Contains("SlidePathRules.Walk(h, s.Release"), W, "source: CloudPath runs downhill on the slide's own path");
        }

        /// <summary>AV-C12: the cloud follows the terrain's fall line, not a traversing trail.</summary>
        // AV-C13 the cloud's own wind. The vanilla steam graph drifts with a wind texture; the city's wind blew the cloud across the slope
        // whatever its path. WindField blows down each live cloud's path (DownhillDir) and is calm elsewhere, in the wind texture's layout;
        // a cross-slope city wind fails DriftFollowsPath (fault fixture); a flat or rising path gets no drift. Source gate: the wind system
        // puts the field on the cloud's graph after VFXSystem in Rendering.
        private static void CloudWind()
        {
            const string W = "AV-C13";
            // A cloud path down a fall line toward +z (the Steep Gullies case: 801 -> 769 -> 746 m over 55 m)
            float3[] path = { new float3(-2179.6f, 801.2f, -2457.4f), new float3(-2180.0f, 768.8f, -2433.9f), new float3(-2186.3f, 745.8f, -2411.5f) };
            float2 down = AvalancheCloudRules.DownhillDir(path);
            Check(math.abs(math.length(down) - 1f) < 1e-4f && down.y > 0.98f, W, "DownhillDir of a +z fall line is not about (0, 1)");
            float2[] field = AvalancheCloudRules.WindField(new[] { path }, AvalancheCloudRules.DriftWind);
            Check(field.Length == AvalancheCloudRules.WindTextureSize * AvalancheCloudRules.WindTextureSize, W, "the field is not the wind texture's 64 x 64 cells");
            Check(AvalancheCloudRules.DriftFollowsPath(field, path, 5f, AvalancheCloudRules.DriftWind), W, "the cloud's own wind does not blow down its path at every point");
            float2 far = AvalancheCloudRules.SampleWind(field, new float2(3000f, 3000f));
            Check(math.lengthsq(far) == 0f, W, "the field is not calm 5 km away from the cloud");
            // the layout: cell (x, y) at index x + 64 y, as CellMapSystem.GetCell / WindTextureSystem (a cell is 224 m; the map's corner is -7168)
            int2 c = AvalancheCloudRules.WindCell(new float2(-7168f + 224f * 10.5f, -7168f + 224f * 20.5f));
            Check(c.x == 10 && c.y == 20, W, "WindCell does not follow CellMapSystem.GetCell (cell " + c.x + ", " + c.y + ")");
            float2[] one = AvalancheCloudRules.WindField(new[] { new[] { new float3(-7168f + 224f * 10.5f, 100f, -7168f + 224f * 20.5f), new float3(-7168f + 224f * 10.5f, 50f, -7168f + 224f * 20.5f + 60f) } }, 1f);
            Check(one[10 + 64 * 20].y > 0.99f && math.lengthsq(one[10 + 64 * 30]) == 0f && math.lengthsq(one[30 + 64 * 20]) == 0f, W, "the field does not sit at index x + 64 y");
            // FAULT FIXTURE: the city's wind blowing across the slope (+x, the measured A/B direction) is not a drift down the path
            var city = new float2[field.Length];
            for (int i = 0; i < city.Length; i++)
                city[i] = new float2(1f, 0f);
            Check(!AvalancheCloudRules.DriftFollowsPath(city, path, 5f, AvalancheCloudRules.DriftWind), W, "FAULT FIXTURE: a cross-slope city wind passes DriftFollowsPath");
            Check(!AvalancheCloudRules.DriftFollowsPath(new float2[field.Length], path, 5f, AvalancheCloudRules.DriftWind), W, "FAULT FIXTURE: a calm (or NaN-free zero) field passes DriftFollowsPath");
            // a flat or rising path drifts nowhere; two clouds keep their own directions
            float3[] rising = { new float3(0f, 100f, 0f), new float3(0f, 120f, 60f) };
            Check(math.lengthsq(AvalancheCloudRules.DownhillDir(rising)) == 0f && math.lengthsq(AvalancheCloudRules.DownhillDir(new[] { path[0] })) == 0f, W, "a rising or one-point path gets a drift");
            float3[] east = { new float3(3000f, 900f, 3000f), new float3(3080f, 850f, 3000f) };
            float2[] two = AvalancheCloudRules.WindField(new[] { path, east }, AvalancheCloudRules.DriftWind);
            Check(AvalancheCloudRules.DriftFollowsPath(two, path, 5f, AvalancheCloudRules.DriftWind) && AvalancheCloudRules.DriftFollowsPath(two, east, 5f, AvalancheCloudRules.DriftWind), W, "two clouds far apart do not each drift down their own path");
            // source gate: the wind system swaps the texture on the cloud's graph, after VFXSystem in Rendering, from the live sets' paths
            string wind = File.Exists(Path.Combine(SystemsDir, "SkiAvalancheCloudWindSystem.cs")) ? Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudWindSystem.cs"))) : "";
            Check(wind.Contains("SetTexture(WindTextureId, m_Texture)") && wind.Contains("Shader.PropertyToID(\"WindTexture\")") && wind.Contains("AvalancheCloudRules.WindField(") && wind.Contains("AvalancheCloudAsset.EffectName"),
                  W, "SkiAvalancheCloudWindSystem does not put WindField on the cloud's graph (WindTexture)");
            string modCs = File.Exists("mod/SkiResortMod/Mod.cs") ? File.ReadAllText("mod/SkiResortMod/Mod.cs") : "";
            Check(modCs.Contains("UpdateAfter<SkiAvalancheCloudWindSystem, Game.Effects.VFXSystem>(SystemUpdatePhase.Rendering)"), W, "the wind system is not registered after VFXSystem in Rendering");
            string sys = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs")));
            Check(sys.Contains("Path = (float3[])path.Clone()") && Count(sys, "Revision++") >= 4, W, "the cloud system does not keep each set's path or bump Revision on every set change");
        }

        private static void FallLineCloud()
        {
            const string W = "AV-C12";
            Check(HubRules.LiftRunsServedShown(false, 3) == 3 && HubRules.LiftRunsServedShown(true, 3) == 0 && HubRules.LiftRunsServedShown(false, -1) == 0, "HK-RS", "Trails it serves: the reach count by night or hold, 0 only in the closed summer");
            // A tilted plane falling toward south-east: h = 1000 - 0.5 x(east) ... true descent direction (0.5, -0.3) -> normalized.
            Func<float2, float> plane = p => 1000f - 0.5f * p.x + 0.3f * p.y;   // gradient (-0.5, 0.3): downhill = (+0.5, -0.3)
            float2 trueDown = math.normalize(new float2(0.5f, -0.3f));
            float2[] path = AvalancheCloudRules.FallLine(new float2(0f, 0f), plane, 150f, AvalancheCloudRules.FallStepM);
            float2 dir = math.normalize(path[path.Length - 1] - path[0]);
            float ang = math.degrees(math.acos(math.clamp(math.dot(dir, trueDown), -1f, 1f)));
            bool nonInc = true;
            for (int i = 1; i < path.Length; i++)
                nonInc &= plane(path[i]) <= plane(path[i - 1]) + 1e-3f;
            float len = math.distance(path[0], path[path.Length - 1]);
            Check(path.Length >= 5 && ang < 15f && nonInc && len > 145f && len < 151f, W, "tilted plane: fall line within 15 degrees of the gradient, heights non-increasing, the stretch's length (" + ang.ToString("F1") + " deg, " + len.ToString("F0") + " m)");
            Check(AvalancheCloudRules.PathFollowsFallLine(path, plane, 15f), W, "the fall line passes PathFollowsFallLine");
            // A traversing trail spine: runs north-south (z) on a plane that falls toward the east (-x). Its own gradient is perpendicular.
            Func<float2, float> eastFall = p => 1000f - 0.4f * p.x;
            float2[] traverse = { new float2(0f, 0f), new float2(0f, -20f), new float2(0f, -40f), new float2(0f, -60f) };
            Check(!AvalancheCloudRules.PathFollowsFallLine(traverse, eastFall, 15f), W, "FAULT FIXTURE: a trail spine that traverses the slope is not the fall line");
            float2[] east = AvalancheCloudRules.FallLine(new float2(0f, 0f), eastFall, 100f, 15f);
            Check(east.Length >= 2 && math.abs(east[east.Length - 1].y) < 1f && east[east.Length - 1].x > 99f, W, "on that slope the fall line runs straight across the traverse (east)");
            // A valley: falls south and toward the axis x = 0 (V shaped, rim 50 m): from the flank the path runs into the axis.
            Func<float2, float> valley = p => 1000f + 0.3f * p.y + 0.4f * math.abs(p.x);
            float2[] vp = AvalancheCloudRules.FallLine(new float2(60f, 0f), valley, 240f, 15f);
            bool vNon = true;
            for (int i = 1; i < vp.Length; i++)
                vNon &= valley(vp[i]) <= valley(vp[i - 1]) + 1e-3f;
            Check(vp.Length >= 5 && vNon && math.abs(vp[vp.Length - 1].x) < 60f && vp[vp.Length - 1].y < -40f, W, "valley: heights non-increasing and the path runs toward the axis and down");
            // Flat ground gives no path; a short slope stops where it flattens.
            Check(AvalancheCloudRules.FallLine(float2.zero, p => 500f, 100f, 15f).Length == 1, W, "flat ground: only the start point (callers fall back to the spine)");
            Func<float2, float> toFlat = p => p.y > -60f ? 1000f + 0.5f * p.y : 970f;   // steep for 60 m, then flat
            float2[] sf = AvalancheCloudRules.FallLine(float2.zero, toFlat, 300f, 15f);
            Check(sf.Length >= 3 && sf[sf.Length - 1].y > -90f, W, "the path stops where the slope flattens under the runout angle");
        }
    }
}
