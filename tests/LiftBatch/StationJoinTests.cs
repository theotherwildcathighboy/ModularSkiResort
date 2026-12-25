// A station's stub joins the end of a lift line (StationJoinRules, StationJoinSystem). Where-tags `join/...`.
// SJ-1 the game's test, against the placements seen in game when both bands were 6..20.
// SJ-2 every lift type of the catalog: the band per type, and a top on every even slope up to MaxSlope joins with OverlapM to spare. The
//      bands come from gamedata-mirror. A changed band, lot depth or stub fails here.
// SJ-3 the T-bar (a line band of 1..5.1): a level lot and its half fill pad.
// SJ-4 the reach is no larger than needed: unchanged over the limit, never above the prefab's own band, nothing for the tram.
// SJ-5 bad numbers change nothing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class StationJoinTests
    {
        private const float Eps = 1e-3f;

        private static Func<bool, string, string, bool> s_Check;
        private static readonly List<string> s_Report = new List<string>();

        public static IReadOnlyList<string> Report => s_Report;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            s_Report.Clear();
            Sj1Seen();
            if (!Band("SkiLiftMarkerPiece", out float stubMin, out float stubMax))
                return;
            Sj2Types(stubMin, stubMax);
            Sj3TBar(stubMin, stubMax);
            Sj4Limits(stubMin);
            Sj5BadNumbers(stubMin);
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>m_HeightRange of a net piece in gamedata-mirror.</summary>
        private static bool Band(string piece, out float min, out float max)
        {
            min = max = float.NaN;
            string path = CatalogTests.RepoFile("gamedata-mirror/ImportedData/" + piece + "/" + piece + ".Prefab");
            if (!Check(path != null, "join/mirror", piece + ".Prefab not found in gamedata-mirror"))
                return false;
            Match m = Regex.Match(File.ReadAllText(path), @"""m_HeightRange"":\s*\{[^{}]*?""min"":\s*(-?[0-9.]+)[^{}]*?""max"":\s*(-?[0-9.]+)");
            if (!Check(m.Success, "join/mirror", piece + ": no m_HeightRange"))
                return false;
            min = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            max = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return true;
        }

        private static void Sj1Seen()
        {
            foreach (float rise in new[] { -6.5f, 13.0f })
                Check(StationJoinRules.Joins(6f, 20f, 6f, 20f, rise), "join/seen", "a station " + F(rise) + " m over the end joined in game");
            foreach (float rise in new[] { 15.1f, -20.7f, 24.7f, -29.6f })
                Check(!StationJoinRules.Joins(6f, 20f, 6f, 20f, rise), "join/seen", "a station " + F(rise) + " m over the end did not join in game");
            Check(!StationJoinRules.Joins(6f, 20f, 3.8f, 9.5f, 17.8f), "join/seen", "the detachable top 17.8 m over the end does not join with the prefab's band");
            float min = StationJoinRules.BandMin(6f, 9.5f, 17.8f, StationJoinRules.MaxRiseM(16f, -16f));
            Check(StationJoinRules.Joins(min, 20f, 3.8f, 9.5f, 17.8f), "join/seen", "the detachable top 17.8 m over the end joins with " + F(min));
        }

        /// <summary>Lift type, the highest rise and the lowest band limit. Change a row only together with the band, the lot or the stub.</summary>
        private static readonly (string Type, float MaxRise, float Lowest)[] Types =
        {
            ("fixedGrip", 15.6f, -10.6f),
            ("detachable", 20.8f, -14.8f),
            ("gondola", 20.8f, -12.8f),
            ("tram", 15.6f, 6f),
        };

        private static void Sj2Types(float stubMin, float stubMax)
        {
            const string W = "join/types";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                if (def.Role != StationRole.Top)
                    continue;
                int row = Array.FindIndex(Types, t => t.Type == def.LiftTypeId);
                if (!Check(row >= 0, W, def.Prefab + ": no row for lift type " + def.LiftTypeId + " in StationJoinTests.Types"))
                    continue;
                if (!Band(SkiCatalog.Lifts[def.LiftTypeIndex].PiecePrefab, out float lineMin, out float lineMax))
                    continue;
                float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                float lowest = StationJoinRules.LowestMin(stubMin, lineMax, maxRise);
                Check(math.abs(maxRise - Types[row].MaxRise) <= Eps, W, def.Prefab + ": highest rise " + F(maxRise) + ", expected " + F(Types[row].MaxRise));
                Check(math.abs(lowest - Types[row].Lowest) <= Eps, W, def.Prefab + ": lowest band limit " + F(lowest) + ", expected " + F(Types[row].Lowest));
                for (int i = 0; i <= 65; i++)
                {
                    float rise = math.min(maxRise, i * 0.01f * (def.FrontLocalZ - def.StubTipLocalZ));
                    float min = StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise);
                    Check(StationJoinRules.Joins(min, stubMax, lineMin, lineMax, rise), W, def.Prefab + " on a slope of " + i + " %: no join");
                    Check(lineMax - rise - min >= StationJoinRules.OverlapM - Eps, W, def.Prefab + " on a slope of " + i + " %: overlap " +
                          F(lineMax - rise - min));
                }
                s_Report.Add(def.LiftTypeId + ": line band " + F(lineMin) + ".." + F(lineMax) + ", joins up to " + F(maxRise) +
                             " m over the end (prefab band: " + F(lineMax - stubMin) + "), stub band limit down to " + F(lowest));
            }
        }

        /// <summary>The T-bar's own numbers: lot front 8, stub tip -8, line band 1..5.1. Its pad stands half on fill, so the station's height is
        /// not simply the ground under the front edge.</summary>
        private static void Sj3TBar(float stubMin, float stubMax)
        {
            const string W = "join/tbar";
            const float LineMin = 1f, LineMax = 5.1f, Front = 8f, Tip = -8f, PadBack = -20f, FreeSlope = 0.42f, FillPerSlope = 8f, MaxCut = 6f;
            float maxRise = StationJoinRules.MaxRiseM(Front, Tip);
            Check(math.abs(maxRise - 10.4f) <= Eps, W, "highest rise " + F(maxRise) + ", expected 10.4");
            Check(math.abs(StationJoinRules.LowestMin(stubMin, LineMax, maxRise) + 8.8f) <= Eps, W, "lowest band limit, expected -8.8");
            Check(!StationJoinRules.Joins(stubMin, stubMax, LineMin, LineMax, 0f), W, "on level ground the prefab's band does not reach this line");
            for (int i = 0; i <= 65; i++)
            {
                float s = i * 0.01f, low = PadBack * s, high = Front * s;
                float fill = math.clamp((FreeSlope - s) * FillPerSlope, 0f, 0.5f * (high - low));
                float pad = math.max(low + fill, high - MaxCut), end = Tip * s;
                foreach (float rise in new[] { high - end, pad - end })
                {
                    float min = StationJoinRules.BandMin(stubMin, LineMax, rise, maxRise + Eps);
                    Check(StationJoinRules.Joins(min, stubMax, LineMin, LineMax, rise), W, "slope " + i + " %, " + F(rise) + " m over the end: no join");
                }
            }
        }

        private static void Sj4Limits(float stubMin)
        {
            const string W = "join/limits";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                LiftTowerPlanConstants.NetHeightRange(def.LiftTypeId, out _, out float lineMax);
                float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                Check(StationJoinRules.BandMin(stubMin, lineMax, maxRise + 0.1f, maxRise) == stubMin, W, def.Prefab + ": lowered over the limit");
                for (float rise = -30f; rise <= maxRise; rise += 0.5f)
                    Check(StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise) <= stubMin, W, def.Prefab + ": raised at " + F(rise));
                Check(StationJoinRules.BandMin(stubMin, lineMax, 0f, maxRise) >= stubMin - 1f - Eps, W, def.Prefab + ": lowered over 1 m on level ground");
                if (def.LiftTypeId == "tram")
                    Check(StationJoinRules.BandMin(stubMin, lineMax, maxRise, maxRise) == stubMin, W, def.Prefab + ": the tram needs no lower band");
            }
        }

        private static void Sj5BadNumbers(float stubMin)
        {
            const string W = "join/bad";
            Check(StationJoinRules.MaxRiseM(float.NaN, -12f) == 0f && StationJoinRules.MaxRiseM(-12f, 12f) == 0f, W, "MaxRiseM of unknown measures is 0");
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Check(StationJoinRules.BandMin(stubMin, 9.5f, bad, 20f) == stubMin, W, "rise " + bad);
                Check(StationJoinRules.BandMin(stubMin, bad, 5f, 20f) == stubMin, W, "line band " + bad);
            }
        }
    }
}
