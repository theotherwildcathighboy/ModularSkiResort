// A station's stub joins the end of a lift line (StationJoinRules, StationJoinSystem). Where-tags `join/...`.
// SJ-1 the game's test, against the placements seen in game when both bands were 6..20.
// SJ-2 every station of the catalog: the band per type, and a top and a base on every even slope up to MaxSlope join. The
//      bands come from gamedata-mirror. A changed band, lot depth or stub fails here.
// SJ-3 the T-bar's top station. It stands on its level pad (StationAlign.LevelPlane), not at the height of the ground under its front edge.
// SJ-4 the reach is no larger than needed: unchanged over the limit, never narrower than the prefab's own band, no lower one for the tram.
// SJ-5 bad numbers change nothing. SJ-6 a moved station: its stub's offset from an old join would part the bands. SJ-8 it keeps its line end.
// SJ-7 the stub's tip on the line's end: the game would join the inner node instead ("Invalid shape"). SJ-9 every join is by the tip.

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
            Sj3LevelPad(stubMin, stubMax);
            Sj4Limits(stubMin, stubMax);
            Sj5BadNumbers(stubMin, stubMax);
            Sj6Moved(stubMin, stubMax);
            Sj7Tip(stubMin, stubMax);
            Sj8Keeps();
            Sj9ByTip();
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
        /// percent from which a base station needs the higher limit (101 = never up to MaxSlope). NeedsMinTo: up to this slope it needs the lower one (-1 = never). Change a row only together with the band, the
        /// lot or the stub.</summary>
        private static readonly (string Type, float MaxRise, float Lowest, float Highest, int NeedsMinTo, int NeedsMaxFrom)[] Types =
        {
            ("fixedGrip", 15.6f, -10.6f, 23.1f, -1, 101),
            ("detachable", 20.8f, -14.8f, 28.1f, -1, 51),
            ("gondola", 20.8f, -12.8f, 28.3f, -1, 51),
            ("tram", 15.6f, 6f, 30.85f, -1, 35),
            ("tbar", 10.4f, -8.8f, 20f, 5, 101),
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
                    bool enough = i > Types[row].NeedsMinTo && i < Types[row].NeedsMaxFrom;
                    if (def.Role == StationRole.Base && math.abs(rise + stubMax - lineMin) > Eps && math.abs(lineMax - rise - stubMin) > Eps)
                        Check(StationJoinRules.Joins(stubMin, stubMax, lineMin, lineMax, rise) == enough, W, at + "the prefab's own band " + (enough ? "should be enough" : "should not be enough"));
                }
                if (def.Role == StationRole.Top)
                    s_Report.Add(def.LiftTypeId + ": line band " + F(lineMin) + ".." + F(lineMax) + ", joins up to " + F(maxRise) + " m over or under the end " +
                                 "(prefab band: " + F(lineMax - stubMin) + " over, " + F(stubMax - lineMin) + " under), stub band " + F(lowest) + ".." + F(highest) +
                                 " at most");
            }
        }

        /// <summary>The top station of a T-bar: its height over the line's end on four slopes, and a join on every even slope and on a hill that
        /// gets flatter where the pad starts. SJ-2 covers its base.</summary>
        private static void Sj3LevelPad(float stubMin, float stubMax)
        {
            const string W = "join/pad";
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top);
            LiftTowerPlanConstants.NetHeightRange("tbar", out float lineMin, out float lineMax);
            float maxRise = StationJoinRules.MaxRiseM(top.FrontLocalZ, top.StubTipLocalZ), tip = top.StubTipLocalZ;
            float Even(float slope) => StationAlign.LevelPlane(top, (z, x) => slope * (z - tip));   // the line's end is at height 0
            foreach ((float slope, float want) in new[] { (0f, 0f), (0.10f, -0.80f), (0.20f, -1.60f), (0.25f, -2f), (0.28f, -1.52f) })
            {
                float rise = Even(slope);
                Check(math.abs(rise - want) < 0.01f, W, "slope " + F(slope * 100f) + " %: the station stands " + F(rise) + " m over the end, expected " + F(want));
                s_Report.Add("tbar top on its pad, slope " + F(slope * 100f) + " %: " + F(rise) + " m over the end, the prefab's band " +
                             (StationJoinRules.Joins(stubMin, stubMax, lineMin, lineMax, rise) ? "joins" : "does not join") + ", stub band from " +
                             F(StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise)));
            }
            Check(!StationJoinRules.Joins(stubMin, stubMax, lineMin, lineMax, Even(0f)), W, "on level ground the prefab's band does not reach this line");
            for (int i = 0; i <= 65; i++)
            {
                float s = i * 0.01f;
                foreach (float rise in new[] { Even(s), StationAlign.LevelPlane(top, (z, x) => (z < top.PadBackLocalZ ? s : 0.3f * s) * (z - top.PadBackLocalZ) - 0.3f * s * (tip - top.PadBackLocalZ)) })
                {
                    float min = StationJoinRules.BandMin(stubMin, lineMax, rise, maxRise), max = StationJoinRules.BandMax(stubMax, lineMin, rise, maxRise);
                    Check(StationJoinRules.Joins(min, max, lineMin, lineMax, rise), W, "slope " + i + " %, " + F(rise) + " m over the end: no join");
                }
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
                float level = def.LiftTypeId == "tbar" ? 4.4f : 1f;   // the T-bar's rope is so low that its band ends under the stub's
                Check(StationJoinRules.BandMin(stubMin, lineMax, 0f, maxRise) >= stubMin - level - Eps, W, def.Prefab + ": lowered over " + F(level) + " m on level ground");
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
            foreach ((string type, float oldRise) in new[] { ("detachable", 17.8f), ("fixedGrip", 12f), ("gondola", 20f), ("detachable", -8f), ("tram", -15f), ("tbar", 10f), ("tbar", -10f) })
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

        /// <summary>The line starts at z 1575.24 and runs north, the station faces it with yaw 180. The game snaps either stub node onto the end.</summary>
        private static void Sj7Tip(float stubMin, float stubMax)
        {
            const string W = "join/tip";
            StationDef def = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            quaternion yaw = quaternion.RotateY(math.PI);
            float2 axis = StationAlign.Axis(yaw), node = new float2(-919.99f, 1575.24f), next = new float2(-919.99f, 1587.74f);
            Check(!StationAlign.LineLeavesBackward(axis, node, next), W, "the line leaves ahead of the stub");
            foreach ((float z, StationAlign.StubNode want) in new[] { (1567.24f, StationAlign.StubNode.Tip), (1567f, StationAlign.StubNode.Tip),
                                                                     (1570.24f, StationAlign.StubNode.Inner), (1558f, StationAlign.StubNode.None) })
            {
                var at = new float3(-919.99f, 596.1f, z);
                float2 tip = StationAlign.StubTip(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, inner = StationAlign.StubInner(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                StationAlign.StubNode on = StationAlign.StubNodeOn(tip, inner, node);
                Check(on == want, W, "station at z " + F(z) + ": the end lies on " + on + ", expected " + want);
                Check(StationJoinRules.TipIsEnd(axis, inner, tip) && !StationJoinRules.TipIsEnd(axis, tip, inner), W, "station at z " + F(z) + ": the tip is not found");
            }
            // The bands were not the fault: the prefab's own band touches this line as well.
            LiftTowerPlanConstants.NetHeightRange("tbar", out float lineMin, out float lineMax);
            float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
            Check(StationJoinRules.Joins(stubMin, stubMax, lineMin, lineMax, -1.9f) && StationJoinRules.InReach(-1.9f, maxRise), W, "1.9 m under the end");
            // On the ground there (13 %) the game joined the inner node. That holds for every lift type.
            foreach (LiftTypeDef type in SkiCatalog.Lifts)
            {
                if (!Width(type.PiecePrefab, out float width))
                    continue;
                float Stub(float slope) => StationAlign.StubLengthM * math.sqrt(1f + slope * slope);
                Check(StationJoinRules.TipJoinTakesInner(Stub(0f), width), W, type.Id + ": level");
                Check(StationJoinRules.TipJoinTakesInner(Stub(0.13f), width), W, type.Id + ": 13 %");
                Check(StationJoinRules.TipJoinTakesInner(Stub(0.43f), width) == width > 6.5f, W, type.Id + ": 43 %, only the wide lines (gondola, tram) take the inner node");
            }
            Check(!StationJoinRules.InReach(float.NaN, 10f) && !StationJoinRules.InReach(maxRise + 0.1f, maxRise) && !StationJoinRules.InReach(-maxRise - 0.1f, maxRise), W, "reach");
        }

        /// <summary>Every station type, placed up to the reach off a line's end along the line and to the side: the stub runs from behind to the
        /// end, never on the line, and the end stays the stub node nearest the tip's own place. The object tool snaps the tip alone.</summary>
        private static void Sj9ByTip()
        {
            const string W = "join/bytip";
            foreach (StationDef def in SkiCatalog.Stations)
                foreach (float yawDeg in new[] { 0f, 37f, 180f, 271f })
                {
                    quaternion yaw = quaternion.RotateY(math.radians(yawDeg));
                    float2 axis = StationAlign.Axis(yaw), side = new float2(-axis.y, axis.x);
                    float2 tip = StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                    float2 own = StationAlign.StubInner(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                    Check(math.distance(StationJoinRules.JoinedInner(tip, axis, tip), own) < 0.01f, W, def.Prefab + ": the snapped station's stub is not its own");
                    for (float along = -4f; along <= 4f; along += 0.25f)
                        foreach (float across in new[] { 0f, 0.9f, -0.9f, 1.2f, -3f })
                        {
                            float2 end = tip + axis * along + side * across;
                            float off = math.length(new float2(along, across));
                            string at = def.Prefab + ", the end " + F(along) + " m ahead of the tip and " + F(across) + " m aside: ";
                            bool near = math.abs(along) < StationJoinRules.JoinReachM && math.abs(across) < StationAlign.AttachTolM;
                            if (math.abs(math.abs(along) - StationJoinRules.JoinReachM) > Eps)
                                Check(StationJoinRules.Reaches(tip, axis, end) == near, W, at + "reach");
                            if (!near)
                                continue;
                            float2 inner = StationJoinRules.JoinedInner(tip, axis, end);
                            Check(math.dot(end - inner, axis) >= StationAlign.StubLengthM - Eps, W, at + "the stub is " + F(math.dot(end - inner, axis)) + " m long");
                            Check(math.distance(inner, tip) > off + 0.4f, W, at + "the inner node is nearer to the tip's place than the end");
                        }
                }
            // The refused T-bar bases: the end at 1575.24, the station at 1570.2 to 1571.5 turned the right way.
            float2 at1575 = new float2(0f, 1575.24f);
            foreach ((float z, bool want) in new[] { (1567.24f, true), (1570.24f, true), (1570.7f, true), (1571.5f, false), (1564f, true), (1563f, false) })
                Check(StationJoinRules.Reaches(new float2(0f, z + 8f), new float2(0f, 1f), at1575) == want, W, "station at z " + F(z));
            // The stub's prefab row runs from the inner node to the tip. The other way around the start may snap.
            bool2 both = new bool2(true, true);
            Check(math.all(StationJoinRules.TipSnap(new float2(0f, -5f), new float2(0f, -8f), both) == new bool2(false, true)), W, "snap: the row's end is the tip");
            Check(math.all(StationJoinRules.TipSnap(new float2(4f, -12f), new float2(4f, -9f), both) == new bool2(true, false)), W, "snap: the row's start is the tip");
            Check(!math.any(StationJoinRules.TipSnap(new float2(0f, -5f), new float2(0f, -8f), new bool2(true, false))), W, "snap: a snap the game left out stays out");
        }

        /// <summary>Every combination: only the old stub of a station that joins the same end again gets the prefab, and only an end without an
        /// owner that belongs to the moved station gets it as its owner.</summary>
        private static void Sj8Keeps()
        {
            const string W = "join/keeps";
            Check(StationJoinRules.NamesOldStub(true, false, true, true, true), W, "a small move: the old stub is not named");
            Check(!StationJoinRules.NamesOldStub(true, false, true, true, false), W, "a station that leaves its line: the end would lose its tower");
            Check(StationJoinRules.TakesOwner(false, false, false, true), W, "the end does not go back to its station");
            Check(!StationJoinRules.TakesOwner(false, false, true, true), W, "the end of a line whose station leaves or is deleted stays with the station");
            Check(StationJoinRules.KeepsTower(true, true, false), W, "a standing tower can be merged away");
            Check(!StationJoinRules.KeepsTower(false, true, false), W, "a node of another net is marked");
            int named = 0, taken = 0, kept = 0;
            for (int m = 0; m < 32; m++)
            {
                bool Bit(int b) => (m >> b & 1) != 0;
                if (StationJoinRules.NamesOldStub(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4)))
                    named++;
                if (m < 16 && StationJoinRules.TakesOwner(Bit(0), Bit(1), Bit(2), Bit(3)))
                    taken++;
                if (m < 8 && StationJoinRules.KeepsTower(Bit(0), Bit(1), Bit(2)))
                    kept++;
            }
            Check(named == 1 && taken == 1 && kept == 1, W, named + ", " + taken + " and " + kept + " combinations, expected 1 each");
        }

        /// <summary>m_Width of a net piece in gamedata-mirror.</summary>
        private static bool Width(string piece, out float width)
        {
            width = float.NaN;
            string path = CatalogTests.RepoFile("gamedata-mirror/ImportedData/" + piece + "/" + piece + ".Prefab");
            Match m = path == null ? Match.Empty : Regex.Match(File.ReadAllText(path), @"""m_Width"":\s*([0-9.]+)");
            if (!Check(m.Success, "join/mirror", piece + ": no m_Width"))
                return false;
            width = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            return true;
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
