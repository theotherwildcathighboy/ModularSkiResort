// tests/ResortBatch/HazardCloudTests.cs - 1.1 T357: the avalanche powder cloud's plan (AvalancheCloudRules, pure) and its source gates.
//   AV-C1  Point count: 1 + ceil(L / 80 m), clamped to [3, 6]; no path (L < 1 m) = no points.
//   AV-C2  Stagger 1-3 s (L / 120 m/s), life 5-15 s (5 + L / 40 m), in simulation frames (60 a second); every point burns the same life.
//   AV-C3  The points run downhill: the first at the path's start (the start zone), the last at its end (the runout end), evenly spaced by
//          plan length, delays rising from 0 to the stagger; each faces down its segment.
//   AV-C4  One rumble, on the middle point.
//   AV-C5  Admit order: options, readiness, path, the trail's live set, the frame cap, the live cap.
//   AV-C6  Options off: either "Mountain hazards" or "Avalanches" off = no cloud, whatever else holds.
//   AV-C7  The budget: MaxLiveSets x MaxPoints fits the cloud prefab's own VFX cap (CloudMaxCount): no instance is dropped silently.
//   AV-C8  Source gate: the owner archetype carries EffectInstance (never saved) and none of Object / Static / EditorContainer / CullingInfo
//          / Owner; Slide asks for the cloud once, through the try/catch helper (a cloud error never breaks a slide); the system is
//          registered after SkiHazardSystem.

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
            Source();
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
            Check(AvalancheCloudRules.StaggerS(60f) == 1f, "AV-C2", "a short path does not stagger the minimum 1 s");
            Check(Math.Abs(AvalancheCloudRules.StaggerS(240f) - 2f) < 1e-4, "AV-C2", "a 240 m path does not stagger 2 s");
            Check(AvalancheCloudRules.StaggerS(1000f) == 3f, "AV-C2", "a long path does not stagger the maximum 3 s");
            Check(AvalancheCloudRules.LifeS(0f) == 5f, "AV-C2", "no path does not burn the minimum 5 s");
            Check(Math.Abs(AvalancheCloudRules.LifeS(200f) - 10f) < 1e-4, "AV-C2", "a 200 m path does not burn 10 s");
            Check(AvalancheCloudRules.LifeS(2000f) == 15f, "AV-C2", "a long path does not burn the maximum 15 s");
            CloudPoint[] p = AvalancheCloudRules.Plan(Line(240f));
            Check(p.Length > 0 && p[p.Length - 1].DelayFrames == 120, "AV-C2", "the last point of a 240 m path does not start 120 frames (2 s) in");
            bool same = true;
            foreach (CloudPoint q in p)
                same &= q.LifeFrames == (int)Math.Round(AvalancheCloudRules.LifeS(240f) * AvalancheCloudRules.FramesPerSecond);
            Check(same, "AV-C2", "a point does not burn LifeS x 60 frames");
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
    }
}
