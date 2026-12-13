// SeasonDressRules - the pure rules of two building passes (r152). Linked into tests/BuildingBatch (SeasonDressTests, SD1-SD8).
//
// Summer furniture (SkiSummerFurnitureSystem): the vanilla parasols and deck chairs on our lodges carry WeatherObject m_ForbidSnow
// (WeatherObject.cs:38-41): the game removes them only while the lodge's own Surface.m_AccumulatedSnow is at least 15
// (SubObjectSystem.cs:3382-3385, 1.7.0f1). That is the lodge roof's weather, not the resort's season: a warm April afternoon with every
// trail open brought the pool parasols back on a snowy mountain (the r140 check, C-base-cb-apr-1530). The resort's season decides now:
// while the building's ski area is in season, its summer-only props are put away the way the game itself puts them away (deleted, so a
// deck chair's seat goes with it), and out of season the game rebuilds them from the prefab rows.
// - StoreSummerFurniture: the season of one building. Its ski area decides once that area's season is known (OffSeasonStaffSystem); a
//   building in no area follows the whole resort (put away while any known area is in season). Nothing known: the game's own rule.
// - IsSummerOnly: a prop the game itself forbids on snow (ObjectRequirementElement m_ForbidFlags has Snow).
//
// Row retrofit (SubObjectRetrofitSystem): a building keeps the sub-objects it was built with. A later prefab row (the gondola base's back
// roof light of r136) reaches an old building only when the game rebuilds its sub-objects (an Updated owner or a SubObjectsUpdated
// event). Once per load each of our buildings is compared with its prefab rows: when an unconditional row has no sub-object of its
// prefab (or a variant of it) at its place, the game rebuilds that building's sub-objects once.
// - MissingRows: the rows a building lacks, in plan (x, z of the building's frame). A row counts only when it always spawns: probability
//   100, no random group, on the building's own frame (parent mesh 0 or the lot), and no requirement (weather, wealth: the game may
//   rightly leave it out). A sub-object matches a row when its key (the row prefab; a variant maps to its placeholder) is the same and it
//   stands within MatchToleranceM in plan.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SeasonDressRules
    {
        /// <summary>The game's snow threshold of a placeholder requirement (WetnessSystem.SNOW_REQUIREMENT_LIMIT, 1.7.0f1). Named here for
        /// the logs only: the summer furniture rule never reads the lodge's snow.</summary>
        public const int GameSnowLimit = 15;

        /// <summary>ObjectRequirementFlags.Snow = 4 (1.7.0f1 ObjectRequirementFlags.cs; the system asserts it once per load). The rule takes the bits as an
        /// int so the test host needs no game types.</summary>
        public const int SnowFlag = 4;

        /// <summary>Whether a building's summer-only props are put away now. <paramref name="inArea"/>: the building belongs to a ski area;
        /// then that area decides once its season is known (<paramref name="areaKnown"/>, <paramref name="areaInSeason"/>). A building in
        /// no area follows the resort: put away while any known area is in season (<paramref name="inSeasonAreas"/> &gt; 0). Nothing
        /// known: false (the game's own snow rule, the shipped look).</summary>
        public static bool StoreSummerFurniture(bool inArea, bool areaKnown, bool areaInSeason, int inSeasonAreas)
        {
            if (inArea)
                return areaKnown && areaInSeason;
            return inSeasonAreas > 0;
        }

        /// <summary>A prop the game itself removes on snow: any of its requirement rows forbids Snow (<paramref name="forbidFlags"/>, the
        /// ObjectRequirementElement m_ForbidFlags bits of the prefab, ORed).</summary>
        public static bool IsSummerOnly(int forbidFlags) => (forbidFlags & SnowFlag) != 0;

        /// <summary>A building that flips from put away to shown asks the game for one rebuild of its sub-objects (the props come back
        /// from the prefab rows, and the game's snow rule applies again). Also once per load for a building with summer-only rows that is
        /// shown at its first look: a save made in season holds no parasols. <paramref name="storedThisLoad"/>: props of it were put
        /// away since the load; <paramref name="checkedThisLoad"/>: its first shown look already asked.</summary>
        public static bool AskRebuildOnShow(bool storedThisLoad, bool checkedThisLoad, bool hasSummerRows) =>
            storedThisLoad || (!checkedThisLoad && hasSummerRows);

        // ---- the row retrofit -----------------------------------------------------------------------------------------------------

        /// <summary>A sub-object stands at its row when it is this close in plan (m): the game places a row exactly; a vanilla snap or a
        /// placement on the terrain moves only the height.</summary>
        public const float MatchToleranceM = 0.5f;

        /// <summary>One prefab row of a building (Game.Prefabs.SubObject), as the rule needs it.</summary>
        public struct Row
        {
            public int Key;            // the row prefab (a placeholder for a random prop)
            public float2 Xz;          // the row's place in the building's frame (x, z)
            public int Probability;    // m_Probability (100 = always)
            public int Group;          // m_GroupIndex (0 = no random group)
            public int Parent;         // m_ParentIndex (0 = the building's mesh, -1 = the lot; other meshes are skipped)
            public bool Conditional;   // the row prefab, or a variant of it, has a requirement (weather, wealth, ...)
            public bool Placement;     // an edge or course placement flag (a net's row)
        }

        /// <summary>One sub-object the building has: its key (its prefab, or the placeholder row it is a variant of) and its place in the
        /// building's frame.</summary>
        public struct Have
        {
            public int Key;
            public float2 Xz;
        }

        /// <summary>The row always spawns, so a building that lacks it is old (or lost it to a tool).</summary>
        public static bool AlwaysSpawns(in Row r) =>
            r.Probability >= 100 && r.Group == 0 && (r.Parent == 0 || r.Parent == -1) && !r.Conditional && !r.Placement;

        /// <summary>The rows of <paramref name="rows"/> that always spawn and have no sub-object of <paramref name="have"/> with their key
        /// within MatchToleranceM. Each sub-object answers one row at most (two lamps on one spot need two). Returns the count and adds
        /// the row indices to <paramref name="missing"/> when it is not null.</summary>
        public static int MissingRows(IReadOnlyList<Row> rows, IReadOnlyList<Have> have, List<int> missing = null)
        {
            if (rows == null)
                return 0;
            int n = have?.Count ?? 0;
            var used = new bool[n];
            int count = 0;
            float tol2 = MatchToleranceM * MatchToleranceM;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                if (!AlwaysSpawns(r) || !math.all(math.isfinite(r.Xz)))
                    continue;
                bool found = false;
                for (int j = 0; j < n && !found; j++)
                {
                    if (used[j] || have[j].Key != r.Key)
                        continue;
                    if (math.lengthsq(have[j].Xz - r.Xz) <= tol2)
                    {
                        used[j] = true;
                        found = true;
                    }
                }
                if (found)
                    continue;
                count++;
                missing?.Add(i);
            }
            return count;
        }

        /// <summary>A world point in the building's frame (x, z): the inverse of the building's yaw about its position.</summary>
        public static float2 LocalXz(float3 world, float3 ownerPos, quaternion ownerRot)
        {
            float3 local = math.mul(math.inverse(ownerRot), world - ownerPos);
            return local.xz;
        }
    }
}
