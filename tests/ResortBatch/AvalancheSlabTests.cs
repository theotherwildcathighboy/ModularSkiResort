// tests/ResortBatch/AvalancheSlabTests.cs - a slide reads as a slide (AvalancheSlabRules, pure) and its source gates.
//   AV-L1  Proportions: the slab and track at most 50 m and a third of the slide's length wide (never under 16 m), the deposit 1.2 x that;
//          so every slide from 63 m (the shortest natural one) to 600 m long is at least MinAspect (2.5) times longer than its widest part.
//   AV-L2  The fault fixture (Steep Gullies): a 278 m wide trail, the controlled release 282-297 m (crown 250.5 m, 46.5 m
//          long), the slab 0.86 of the room, on a spine 34 degrees off the fall line. The old shape fails the gate on both counts
//          (aspect and direction); the r234 shape passes.
//   AV-L3  The course: on a plane whose fall line runs 34 degrees off a straight spine, the center line runs down the fall line (within
//          MaxFallAngleDeg) while the room allows, starts centered, never leaves the room; flat ground or a spine running uphill
//          give no drift; a narrow trail keeps the slide on the spine.
//   AV-L4  Source gates: Edge caps with AvalancheSlabRules and reads the center line, Distance reads the offset from the center line,
//          both look branches of SkiHazardSystem.Look.cs take the course, the controlled release's end is ControlToM (no longer cut
//          at the natural runout's end), and the controlled run is long enough for ControlLengthM crown to toe.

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
            Course();
            Sources();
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

        /// <summary>The spine frame's fall line components for a spine <paramref name="offDeg"/> off the fall line (toward -offset).</summary>
        private static void Plane(float offDeg, int n, out float[] along, out float[] across, float grade = 0.7f)
        {
            along = new float[n];
            across = new float[n];
            float a = math.radians(offDeg);
            for (int i = 0; i < n; i++)
            {
                along[i] = grade * math.cos(a);
                across[i] = -grade * math.sin(a);
            }
        }

        /// <summary>The course's direction in the spine frame (x along, y across) against the fall line's, in degrees.</summary>
        private static float CourseAngle(float[] c, float stepM, float offDeg)
        {
            float len = (c.Length - 1) * stepM;
            float2 dir = new float2(len, c[c.Length - 1] - c[0]);
            float a = math.radians(offDeg);
            return AvalancheSlabRules.AngleDeg(dir, new float2(math.cos(a), -math.sin(a)));
        }

        private static void Fixture()
        {
            // the old shape (before r234): crown 250.5 m, toe 297 m, slab half 0.86 x (139 m - 4.5 m), along the spine (34 degrees off)
            float oldLen = 297f - 250.5f, oldWidest = 2f * 0.86f * (139f - 4.5f);
            bool oldReads = AvalancheSlabRules.ReadsAsSlide(oldLen, oldWidest, 34f);
            Check(!oldReads && oldLen < AvalancheSlabRules.MinAspect * oldWidest && 34f > AvalancheSlabRules.MaxFallAngleDeg, "AV-L2",
                $"fault fixture: the old Steep Gullies band ({oldLen:F0} m long, {oldWidest:F0} m wide, 34 degrees off the fall line) fails the gate on its " +
                "aspect and its direction");
            // the r234 shape: crown 241 m, toe 392 m (110 m past the start zone), capped width, the course down the fall line
            float len = 392f - 241f, widest = 2f * AvalancheSlabRules.DepositHalfCap(len);
            const float step = 2f;
            int n = (int)(len / step) + 1;
            Plane(34f, n, out float[] along, out float[] across);
            var room = new float[n];
            for (int i = 0; i < n; i++)
                room[i] = AvalancheSlabRules.Room(139f, len);
            float[] c = AvalancheSlabRules.CenterLine(along, across, room, step);
            float angle = CourseAngle(c, step, 34f);
            Check(AvalancheSlabRules.ReadsAsSlide(len, widest, angle) && len >= AvalancheSlabRules.ControlLengthM && widest <= 60f + 1e-3f, "AV-L2",
                $"the r234 shape on the same trail: {len:F0} m long, {widest:F0} m wide at most, its course {angle:F1} degrees off the fall line (want at most " +
                $"{AvalancheSlabRules.MaxFallAngleDeg})");
            float spineOnly = CourseAngle(new float[n], step, 34f);
            Check(!AvalancheSlabRules.ReadsAsSlide(len, widest, spineOnly), "AV-L2",
                $"fault fixture: the same narrow slide left on the spine runs {spineOnly:F0} degrees off the fall line and fails the direction gate");
        }

        private static void Course()
        {
            const float step = 2f;
            const int n = 76;   // 150 m
            foreach (float off in new[] { 34f, -34f, 15f, 45f })
            {
                Plane(off, n, out float[] along, out float[] across);
                var room = new float[n];
                for (int i = 0; i < n; i++)
                    room[i] = 80f;
                float[] c = AvalancheSlabRules.CenterLine(along, across, room, step);
                float angle = CourseAngle(c, step, off);
                bool inside = true;
                foreach (float v in c)
                    inside &= math.abs(v) <= 80f + 1e-3f;
                Check(angle <= 1f && inside && math.abs(c[0] + c[n - 1]) < 1f, "AV-L3",
                    $"a spine {off:F0} degrees off the fall line: the course runs {angle:F2} degrees off it, centered (start {c[0]:F1} m, end {c[n - 1]:F1} m), inside the room");
            }
            {
                Plane(34f, n, out float[] along, out float[] across);
                var room = new float[n];
                for (int i = 0; i < n; i++)
                    room[i] = 20f;
                float[] c = AvalancheSlabRules.CenterLine(along, across, room, step);
                float most = 0f;
                foreach (float v in c)
                    most = math.max(most, math.abs(v));
                float angle = CourseAngle(c, step, 34f);
                Check(most <= 20f + 1e-3f && angle < 34f, "AV-L3",
                    $"a room of +-20 m: the course stays inside it (at most {most:F1} m) and still leans toward the fall line ({angle:F1} degrees, the spine 34)");
                float[] none = AvalancheSlabRules.CenterLine(along, across, new float[n], step);
                bool zero = true;
                foreach (float v in none)
                    zero &= v == 0f;
                Check(zero, "AV-L3", "a narrow trail (no room): the slide stays on the spine");
            }
            Check(AvalancheSlabRules.Drift(0f, 0f) == 0f && AvalancheSlabRules.Drift(-0.5f, 0.3f) == 0f && AvalancheSlabRules.Drift(0.01f, 0.9f) == 0f &&
                  AvalancheSlabRules.Drift(0.5f, 5f) == AvalancheSlabRules.MaxDrift && Math.Abs(AvalancheSlabRules.Drift(0.5f, -0.25f) + 0.5f) < 1e-5f, "AV-L3",
                "drift: none on flat ground, none where the spine runs uphill or square to the fall line, capped at 1.2 m across per m along");
            Check(AvalancheSlabRules.CenterLine(new float[0], new float[0], new float[0], 2f) == null &&
                  AvalancheSlabRules.CenterLine(new float[3], new float[2], new float[3], 2f) == null, "AV-L3", "no samples (or mismatched ones): no course");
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

        private static void Sources()
        {
            string look = Code(File.ReadAllText(Path.Combine(SystemsDir, "AvalancheLookRules.cs")));
            string hz = Code(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs")));
            int edge = look.IndexOf("public static float Edge(", StringComparison.Ordinal), dist = look.IndexOf("public static float Distance(", StringComparison.Ordinal);
            string edgeBody = edge >= 0 ? look.Substring(edge, Math.Min(1600, look.Length - edge)) : "";
            string distBody = dist >= 0 ? look.Substring(dist, Math.Min(500, look.Length - dist)) : "";
            Check(edgeBody.Contains("AvalancheSlabRules.HalfCap(k.LengthM)") && edgeBody.Contains("k.CenterAt(atM)") && distBody.Contains("offM - k.CenterAt(atM)"),
                "AV-L4", "source: Edge caps the slide's width (AvalancheSlabRules) around its center line, Distance reads the offset from that line");
            Check(Count(hz, "Course(trail, ref look);") == 2 && hz.Contains("AvalancheSlabRules.CenterLine(") &&
                  !hz.Contains("math.min(m.DebrisToCm / 100f, fromM + AvalancheLookRules.ControlRun") && Count(hz, "ControlToM(trail, m)") == 2, "AV-L4",
                "source: both look branches (natural slide, controlled release) take the fall-line course; both controlled releases end at ControlToM");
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
