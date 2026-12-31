// LodgeWalkRules: the Grand Lodge's front guest area joins the street again. Test groups:
// - LW1: the 1.1.0 front area is found, in any node order
// - LW2: the rear area, the 1.0 front area, a repaired area and empty input are left alone (one-time, no saved field)
// - LW3: the repaired area lies within the game's 10 m link range of the two inner front markers, with room for a slope; the shipped one does not
// - LW4: the walk is narrow: under a quarter of the whole area
// - LW5: the lodge name is the shipped catalog name
// - LW6: every road lodge prefab in the mirror: a front marker within the link range of a guest area, or LodgeWalkRules repairs that area

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace BuildingBatch
{
    internal static class LodgeWalkTests
    {
        private const string kAccessMarker = "d69b0d6310cb4f5469934fd93238e54b";
        private const float kSlopeRoomM = 2.5f;

        private static float3[] Rect(float x0, float x1, float z0, float z1, float y = 0.01f) =>
            new[] { new float3(x1, y, z0), new float3(x0, y, z0), new float3(x0, y, z1), new float3(x1, y, z1) };

        /// <summary>Distance on the ground from a point outside a polygon to its nearest edge.</summary>
        private static float Distance(float3[] poly, float x, float z)
        {
            float best = float.MaxValue;
            for (int i = 0; i < poly.Length; i++)
            {
                float3 a = poly[i], b = poly[(i + 1) % poly.Length];
                float dx = b.x - a.x, dz = b.z - a.z, len = dx * dx + dz * dz;
                float t = len > 0f ? Math.Max(0f, Math.Min(1f, ((x - a.x) * dx + (z - a.z) * dz) / len)) : 0f;
                float ex = a.x + t * dx - x, ez = a.z + t * dz - z;
                best = Math.Min(best, (float)Math.Sqrt(ex * ex + ez * ez));
            }
            return best;
        }

        private static float Surface(float3[] poly)
        {
            float sum = 0f;
            for (int i = 0; i < poly.Length; i++)
            {
                float3 a = poly[i], b = poly[(i + 1) % poly.Length];
                sum += a.x * b.z - b.x * a.z;
            }
            return Math.Abs(sum) * 0.5f;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            float3[] shipped = Rect(-14f, 14f, 22.6f, 24.2f), walk = LodgeWalkRules.WithWalk(0.01f);
            check(LodgeWalkRules.IsCutOffFront(shipped) && LodgeWalkRules.IsCutOffFront(shipped.Reverse().ToArray()), "LW1", "the 1.1.0 front area is found");
            check(!LodgeWalkRules.IsCutOffFront(Rect(-14f, 14f, -34f, -27.5f, 0.14f)) && !LodgeWalkRules.IsCutOffFront(Rect(-14f, 14f, 31f, 34f)) &&
                  !LodgeWalkRules.IsCutOffFront(walk) && !LodgeWalkRules.IsCutOffFront(null) && !LodgeWalkRules.IsCutOffFront(new float3[0]), "LW2",
                  "rear area, 1.0 front area, repaired area and empty input are left alone");

            float before = Distance(shipped, LodgeWalkRules.MarkerX, LodgeWalkRules.MarkerZ), after = Distance(walk, LodgeWalkRules.MarkerX, LodgeWalkRules.MarkerZ);
            check(before > LodgeWalkRules.LinkRangeM && after <= LodgeWalkRules.LinkRangeM - kSlopeRoomM, "LW3",
                  $"marker to area {before:0.0} m before, {after:0.0} m after, range {LodgeWalkRules.LinkRangeM:0} m");
            float share = 1f - Surface(shipped) / Surface(walk);
            check(share > 0f && share < 0.25f, "LW4", $"the walk is {share:P0} of the area");
            check(LodgeWalkRules.LodgeName == SkiCatalog.Names.LodgeGrand, "LW5", "the shipped lodge name");

            foreach (string name in new[] { "SkiAFrameDayLodge", "SkiLodgeMid", "SkiLodgeGrand", "SkiSchool", "SkiBusDepot", "SkiBusStation" })
            {
                float best = Nearest(name, out string detail);
                check(best <= LodgeWalkRules.LinkRangeM - kSlopeRoomM, "LW6", $"{name}: nearest front marker to guest area {best:0.0} m{detail}");
            }
        }

        private static float Nearest(string name, out string detail)
        {
            detail = "";
            string path = PrefabPath(name);
            if (path == null)
            {
                detail = " (prefab not found)";
                return float.MaxValue;
            }
            string text = File.ReadAllText(path);
            const string Num = @"(-?[\d.]+(?:[eE][-+]?\d+)?)", Pos = @"\{[^{}]*?""x"":\s*" + Num + @",\s*""y"":\s*" + Num + @",\s*""z"":\s*" + Num;
            float F(Group g) => float.Parse(g.Value, CultureInfo.InvariantCulture);
            var markers = Regex.Matches(text, kAccessMarker + @"""[^{}]*?""m_Position"":\s*" + Pos).Cast<Match>().Select(m => new float3(F(m.Groups[1]), F(m.Groups[2]), F(m.Groups[3]))).ToList();
            var areas = Regex.Matches(text, @"""m_NodePositions"":\s*\{[^{}]*?content"":\s*\[(?<body>.*?)\]", RegexOptions.Singleline).Cast<Match>()
                .Select(m => Regex.Matches(m.Groups["body"].Value, Pos).Cast<Match>().Select(n => new float3(F(n.Groups[1]), F(n.Groups[2]), F(n.Groups[3]))).ToArray())
                .Where(a => a.Length >= 3).ToList();
            detail = $" ({markers.Count} markers, {areas.Count} areas)";
            if (markers.Count == 0 || areas.Count == 0)
                return float.MaxValue;
            float front = markers.Max(m => m.z);
            float best = float.MaxValue;
            foreach (float3[] shipped in areas)
            {
                float3[] area = name == LodgeWalkRules.LodgeName && LodgeWalkRules.IsCutOffFront(shipped) ? LodgeWalkRules.WithWalk(shipped[0].y) : shipped;
                foreach (float3 m in markers.Where(m => m.z > front - 0.5f))
                    best = Math.Min(best, Distance(area, m.x, m.z));
            }
            return best;
        }

        private static string PrefabPath(string name)
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, "gamedata-mirror", "ImportedData", name, name + ".Prefab");
                if (File.Exists(p))
                    return p;
            }
            return null;
        }
    }
}
