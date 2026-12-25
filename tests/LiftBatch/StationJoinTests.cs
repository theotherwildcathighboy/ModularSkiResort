// A station's stub joins the end of a lift line (StationJoinRules, StationJoinSystem). Where-tags `join/...`.
// SJ-1 the game's test, against the placements seen in game when both bands were 6..20.
// SJ-2 every station of the catalog: the band per type, and a top and a base on every even slope up to MaxSlope join. The
//      bands come from gamedata-mirror. A changed band, lot depth or stub fails here.
// SJ-3 the T-bar (a line band of 1..5.1): a level lot and its half fill pad.
// SJ-4 the reach is no larger than needed: unchanged over the limit, never narrower than the prefab's own band, no lower one for the tram.
// SJ-5 bad numbers change nothing.
// SJ-6 a station that joined on a slope and then moves to a level line end: its stub's old offset would part the bands.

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
            Sj4Limits(stubMin, stubMax);
            Sj5BadNumbers(stubMin, stubMax);
            Sj6Moved(stubMin, stubMax);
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

        /// <summary>Lift type, the most a station stands over or under the end, the lowest and the highest band limit. NeedsMaxFrom: the slope in
        /// percent from which a base station needs the higher limit (101 = never up to MaxSlope). Change a row only together with the band, the
        /// lot or the stub.</summary>
        private static readonly (string Type, float MaxRise, float Lowest, float Highest, int NeedsMaxFrom)[] Types =
        {
            ("fixedGrip", 15.6f, -10.6f, 23.1f, 101),
            ("detachable", 20.8f, -14.8f, 28.1f, 51),
            ("gondola", 20.8f, -12.8f, 28.3f, 51),
            ("tram", 15.6f, 6f, 30.85f, 35),
        };

        private static void Sj2Types(float stubMin, float stubMax)
        {
            const string W = "join/types";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                int row = Array.FindIndex(Types, t => t.Type == def.LiftTypeId);
                if (!Check(row >= 0, W, def.Prefab + ": no row for lift type " + def.LiftTypeId + " in StationJoinTests.Types"))
                    continue;
                if (!Band(SkiCatalog.Lifts[def.LiftTypeIndex].PiecePrefab, out float lineMin, out float lineMax))
                    continue;
                float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                float lowest = StationJoinRules.LowestMin(stubMin, lineMax, maxRise);
                Check(math.abs(maxRise - Types[row].MaxRise) <= Eps, W, def.Prefab + ": highest rise " + F(maxRise) + ", expected " + F(Types[row].MaxRise));
                Check(math.abs(lowest - Types[row].Lowest) <= Eps, W, def.Prefab + ": lowest band limit " + F(lowest) + ", expected " + F(Types[row].Lowest));
                float highest = StationJoinRules.HighestMax(stubMax, lineMin, maxRise);
                Check(math.abs(highest - Types[row].Highest) <= Eps, W, def.Prefab + ": highest band limit " + F(highest) + ", expected " + F(Types[row].Highest));
                // A top faces uphill and stands over the end, a base faces downhill and stands under it.
                float side = def.Role == StationRole.Top ? 1f : -1f;
                for (int i = 0; i <= 65; i++)
                {
                    float rise = side * math.min(maxRise, i * 0.01f * (def.FrontLocalZ - def.StubTipLocalZ));
                    float min = StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise), max = StationJoinRules.BandMax(stubMax, lineMin, rise, maxRise);
                    string at = def.Prefab + " on a slope of " + i + " %: ";
                    Check(StationJoinRules.Joins(min, max, lineMin, lineMax, rise), W, at + "no join");
                    Check(lineMax - rise - min >= StationJoinRules.OverlapM - Eps, W, at + "overlap " + F(lineMax - rise - min) + " at the lower limit");
                    Check(rise + max - lineMin >= StationJoinRules.OverlapM - Eps, W, at + "overlap " + F(rise + max - lineMin) + " at the upper limit");
                    // Bands that only touch (within rounding) are left out.
                    if (def.Role == StationRole.Base && math.abs(rise + stubMax - lineMin) > Eps)
                        Check(StationJoinRules.Joins(stubMin, stubMax, lineMin, lineMax, rise) == i < Types[row].NeedsMaxFrom, W,
                              at + "the prefab's own band " + (i < Types[row].NeedsMaxFrom ? "should be enough" : "should not be enough"));
                }
                if (def.Role == StationRole.Top)
                    s_Report.Add(def.LiftTypeId + ": line band " + F(lineMin) + ".." + F(lineMax) + ", joins up to " + F(maxRise) + " m over or under the end " +
                                 "(prefab band: " + F(lineMax - stubMin) + " over, " + F(stubMax - lineMin) + " under), stub band " + F(lowest) + ".." + F(highest) +
                                 " at most");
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
            Check(StationJoinRules.HighestMax(stubMax, LineMin, maxRise) == stubMax, W, "a base needs no higher band");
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
                // A base on an even slope: never deeper under the end than its front edge.
                float fall = Tip * s - Front * s, low2 = StationJoinRules.BandMin(stubMin, LineMax, fall, maxRise + Eps);
                Check(StationJoinRules.Joins(low2, StationJoinRules.BandMax(stubMax, LineMin, fall, maxRise + Eps), LineMin, LineMax, fall), W,
                      "slope " + i + " %, " + F(-fall) + " m under the end: no join");
            }
        }

        private static void Sj4Limits(float stubMin, float stubMax)
        {
            const string W = "join/limits";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                LiftTowerPlanConstants.NetHeightRange(def.LiftTypeId, out float lineMin, out float lineMax);
                float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                Check(StationJoinRules.BandMin(stubMin, lineMax, maxRise + 0.1f, maxRise) == stubMin, W, def.Prefab + ": lowered over the limit");
                Check(StationJoinRules.BandMax(stubMax, lineMin, -maxRise - 0.1f, maxRise) == stubMax, W, def.Prefab + ": raised under the limit");
                Check(StationJoinRules.BandMax(stubMax, lineMin, 0f, maxRise) == stubMax, W, def.Prefab + ": raised on level ground");
                for (float rise = -30f; rise <= 30f; rise += 0.5f)
                {
                    float min = StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise), max = StationJoinRules.BandMax(stubMax, lineMin, rise, maxRise);
                    Check(min <= stubMin && max >= stubMax, W, def.Prefab + ": narrower at " + F(rise));
                    Check(min == stubMin || max == stubMax, W, def.Prefab + ": wider on both sides at " + F(rise));
                }
                Check(StationJoinRules.BandMin(stubMin, lineMax, 0f, maxRise) >= stubMin - 1f - Eps, W, def.Prefab + ": lowered over 1 m on level ground");
                if (def.LiftTypeId == "tram")
                    Check(StationJoinRules.BandMin(stubMin, lineMax, maxRise, maxRise) == stubMin, W, def.Prefab + ": the tram needs no lower band");
            }
        }

        /// <summary>The line's end and the station's front stand on level ground at height 100. The stub node still stands
        /// <paramref name="oldRise"/> off the station, as a move copies it.</summary>
        private static void Sj6Moved(float stubMin, float stubMax)
        {
            const string W = "join/moved";
            const float Ground = 100f;
            foreach ((string type, float oldRise) in new[] { ("detachable", 17.8f), ("fixedGrip", 12f), ("gondola", 20f), ("detachable", -8f), ("tram", -15f) })
            {
                LiftTowerPlanConstants.NetHeightRange(type, out float lineMin, out float lineMax);
                float copied = Ground - oldRise, healed = StationJoinRules.StubY(Ground);
                string at = type + ", joined " + F(oldRise) + " m over the old end: ";
                Check(StationJoinRules.OffStation(copied, Ground), W, at + "the copied node height is not seen as off");
                Check(!StationJoinRules.OffStation(healed, Ground), W, at + "a healed stub is still off");
                // Without the heal the band is worked out for a level station (rise 0) while the stub stands elsewhere.
                float min = StationJoinRules.BandMin(stubMin, lineMax, 0f, 20.8f), max = StationJoinRules.BandMax(stubMax, lineMin, 0f, 20.8f);
                Check(StationJoinRules.Joins(min, max, lineMin, lineMax, healed - Ground), W, at + "no join on level ground");
                if (oldRise == 17.8f)
                    Check(!StationJoinRules.Joins(min, max, lineMin, lineMax, copied - Ground), W, at + "the copied height should not join (the fault)");
                if (oldRise == -8f)
                    Check(!StationJoinRules.Joins(min, max, lineMin, lineMax, copied - Ground), W, at + "the copied height should not join (the fault)");
            }
        }

        private static void Sj5BadNumbers(float stubMin, float stubMax)
        {
            const string W = "join/bad";
            Check(StationJoinRules.MaxRiseM(float.NaN, -12f) == 0f && StationJoinRules.MaxRiseM(-12f, 12f) == 0f, W, "MaxRiseM of unknown measures is 0");
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Check(StationJoinRules.BandMin(stubMin, 9.5f, bad, 20f) == stubMin, W, "rise " + bad);
                Check(StationJoinRules.BandMin(stubMin, bad, 5f, 20f) == stubMin, W, "line band " + bad);
                Check(StationJoinRules.BandMax(stubMax, 3.8f, bad, 20f) == stubMax, W, "upper limit, rise " + bad);
                Check(StationJoinRules.BandMax(stubMax, bad, -20f, 20f) == stubMax, W, "upper limit, line band " + bad);
            }
        }
    }
}
