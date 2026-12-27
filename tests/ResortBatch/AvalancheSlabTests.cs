// tests/ResortBatch/AvalancheSlabTests.cs - a slide reads as a slide (AvalancheSlabRules, pure) and its source gates.
//   AV-L1 proportions (every slide at least MinAspect times longer than wide); AV-L2 the Steep Gullies fault fixture (the old band
//   fails on aspect and direction); AV-L4 source gates (Edge, the controlled run's length); AV-L5 one path: everything a slide does
//   takes the path of SlidePathRules (the path itself: tests/TrailBatch SlidePath.cs, AV-P*).

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AvalancheSlabTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Proportions();
            Fixture();
            Sources();
            OnePath();
        }

        private static void Check(bool ok, string id, string what) => s_Check(ok, id, what);

        private static void Proportions()
        {
            Check(AvalancheSlabRules.HalfCap(150f) == 25f && AvalancheSlabRules.HalfCap(600f) == 25f && AvalancheSlabRules.HalfCap(60f) == 10f && AvalancheSlabRules.HalfCap(30f) == 8f &&
                  AvalancheSlabRules.HalfCap(0f) == AvalancheSlabRules.HalfMinM, "AV-L1",
                "the slab's half width: 25 m at most (50 m, the median human-triggered slab), a sixth of the length on a short slide, never under 8 m");
            bool all = true;
            string worst = "";
            for (float len = 63f; len <= 600f; len += 5f)   // the shortest natural slide: 30 m of runout + its 33 m start zone
            {
                float widest = 2f * AvalancheSlabRules.DepositHalfCap(len);
                if (!AvalancheSlabRules.ReadsAsSlide(len, widest, 0f))
                {
                    all = false;
                    worst = $"{len:F0} m long, {widest:F1} m wide";
                }
            }
            Check(all && Math.Abs(AvalancheSlabRules.MinAspect - 2.5f) < 1e-5f, "AV-L1",
                $"every slide 63-600 m long is at least 2.5 times longer than its widest part (deposit fan included){(all ? "" : ": " + worst)}");
        }

        private static void Fixture()
        {
            // the old shape (the band): crown 250.5 m, toe 297 m, slab half 0.86 x (139 m - 4.5 m), along the spine (34 degrees off)
            float oldLen = 297f - 250.5f, oldWidest = 2f * 0.86f * (139f - 4.5f);
            bool oldReads = AvalancheSlabRules.ReadsAsSlide(oldLen, oldWidest, 34f);
            Check(!oldReads && oldLen < AvalancheSlabRules.MinAspect * oldWidest && 34f > AvalancheSlabRules.MaxFallAngleDeg, "AV-L2",
                $"fault fixture: the old Steep Gullies band ({oldLen:F0} m long, {oldWidest:F0} m wide, 34 degrees off the fall line) fails the gate on its " +
                "aspect and its direction");
            // the capped shape: crown 241 m, toe 392 m (110 m past the start zone), capped width
            float len = 392f - 241f, widest = 2f * AvalancheSlabRules.DepositHalfCap(len);
            Check(AvalancheSlabRules.ReadsAsSlide(len, widest, 10f) && len >= AvalancheSlabRules.ControlLengthM && widest <= 60f + 1e-3f && !AvalancheSlabRules.ReadsAsSlide(len, widest, 34f), "AV-L2",
                $"the capped shape on the same trail: {len:F0} m long, {widest:F0} m wide at most, reads as a slide down the slope and not 34 degrees off it");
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

        private static void OnePath()
        {
            const string W = "AV-L5";
            string all = "";
            foreach (string f in Directory.GetFiles(SystemsDir, "SkiHazardSystem*.cs"))
                all += Code(File.ReadAllText(f));
            string path = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Path.cs")));
            Check(Count(all, "SlidePathRules.Path(") == 2 && Count(all, "M.Runout = ") == 2 && Count(all, "m.Runout = ") == 0 && path.Contains("a.M.Runout = SlidePathRules.Runout(path);") &&
                  Count(all, "Request(trail, NameOf(trail), CloudPath(") == 1 && Count(all, "float3[] path = CloudPath(slide);") == 2 &&
                  Count(all, "Request(trail, NameOf(trail), path, slide, pace)") == 2 && Count(all, ".Request(trail,") == 3, W,
                "source: one path (Aimed; MaxSizeOn only measures the slope) feeds the corridor, and every cloud (natural, controlled, the test button) runs on CloudPath");
            Check(Count(all, "TrailRules.PointAt(shape.Pos") == 0 && Count(all, "SlideLook.Of(") == 1 && path.Contains("look.Shape = SlidePathRules.Frame(path"), W,
                "source: no slide follows a trail's spine: the drawn slide stands in its own frame");
        }

        private static void Sources()
        {
            string look = Code(File.ReadAllText(Path.Combine(SystemsDir, "AvalancheLookRules.cs")));
            int edge = look.IndexOf("public static float Edge(", StringComparison.Ordinal);
            string edgeBody = edge >= 0 ? look.Substring(edge, Math.Min(1600, look.Length - edge)) : "";
            Check(edgeBody.Contains("k.HalfCap *") && look.Contains("AvalancheSlabRules.HalfCap(LengthM"), "AV-L4", "source: Edge caps the slide's width (AvalancheSlabRules)");
            Match mn = Regex.Match(look, @"ControlRunMinM\s*=\s*([0-9.]+)f"), sz = Regex.Match(look, @"StartZoneM\s*=\s*([0-9.]+)f"),
                  sh = Regex.Match(look, @"StartZoneSpanShare\s*=\s*([0-9.]+)f");
            float run = mn.Success ? float.Parse(mn.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0f;
            float zone = sz.Success && sh.Success ? float.Parse(sz.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) +
                         float.Parse(sh.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * run : 0f;
            Check(run > 0f && run + zone >= AvalancheSlabRules.ControlLengthM, "AV-L4",
                $"source: the shortest controlled release is {run + zone:F0} m crown to toe (runout {run:F0} m + start zone {zone:F0} m; want {AvalancheSlabRules.ControlLengthM})");
        }
    }
}
