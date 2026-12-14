// SeasonDressRules - the pure rules of two building passes (SkiSeasonDressSystem, SubObjectRetrofitSystem). Linked into tests/BuildingBatch.
// Season dress: while a building's ski area is in season, its roof snow is held at HoldSnow or above, so the game's own snow rule dresses
// it for winter (deleting the props instead makes the game re-create them on every pass). Out of season the weather decides.
// CRITIC RULE: patio furniture stays out all year on purpose: guests eat lunch on the decks in winter, and an empty deck looks dead. Our requirement
// rows name only our building prefabs, so vanilla buildings keep their look.
// Row retrofit: once per load, a building of ours that lacks a row the game always places gets one sub-object rebuild.
// Engine notes: EngineNotes/SeasonDressRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SeasonDressRules
    {
        /// <summary>The game's snow threshold of a placeholder requirement (WetnessSystem.SNOW_REQUIREMENT_LIMIT, 1.7.0f1).</summary>
        public const int GameSnowLimit = 15;

        /// <summary>ObjectRequirementFlags.Snow = 4 (1.7.0f1 ObjectRequirementFlags.cs; the system asserts it once per load). The rules take
        /// the bits as an int so the test host needs no game types.</summary>
        public const int SnowFlag = 4;

        /// <summary>The roof snow held while the area is in season. WetnessSystem lowers m_AccumulatedSnow by at most
        /// ceil(255 x 0.001 x T) per 256-frame tick on a dry day at T degrees C (WetnessSystem.cs:75, :182): 11 at 40 C, 13 at 50 C. A
        /// pass every 32 frames at up to 8 simulation steps a frame (SimulationSystem.cs:255) sees at most one tick between passes, so
        /// 30 never falls under the game's 15. The roof shader reads the value as snow cover (BatchDataHelpers.GetWetness): 30 of 255
        /// is a light dusting (look unverified).</summary>
        public const int HoldSnow = 30;

        /// <summary>Whether a building's roof snow is held now. <paramref name="inArea"/>: the building belongs to a ski area; then that
        /// area decides once its season is known (<paramref name="areaKnown"/>, <paramref name="areaInSeason"/>). A building in no area
        /// follows the resort: held while any known area is in season (<paramref name="inSeasonAreas"/> &gt; 0). Nothing known: false (the
        /// weather decides, the shipped look).</summary>
        public static bool HoldWinterDress(bool inArea, bool areaKnown, bool areaInSeason, int inSeasonAreas)
        {
            if (inArea)
                return areaKnown && areaInSeason;
            return inSeasonAreas > 0;
        }

        /// <summary>Passes of the season dress (32 frames each) a load waits for its areas' seasons before an unknown area falls back to the
        /// weather: 120 passes = 3,840 frames, about a minute at 60 fps. OffSeasonStaffSystem observes an area within seconds of its first
        /// score (seconds in game); the cap only covers an area that is never observed (the off-season system off or failed).</summary>
        public const int SeasonWaitPasses = 120;

        /// <summary>Whether a pass counts toward SeasonWaitPasses: only when the simulation ran since the last counted pass
        /// (<paramref name="simFrameNow"/> differs from <paramref name="simFrameAtLast"/>). The areas' seasons come from the simulation
        /// (OffSeasonStaffSystem scores open runs), so a pause after the load (the game's "paused after loading" option, or a player
        /// reading the map) never ends the wait: counted while paused, the cap ran out after about a minute and the buildings dressed
        /// for summer, then for winter seconds after the unpause. <paramref name="baseline"/>: false for the first pass of a load (it
        /// only records the frame).</summary>
        public static bool WaitPassCounts(bool baseline, uint simFrameAtLast, uint simFrameNow) => baseline && simFrameNow != simFrameAtLast;

        /// <summary>Whether the season dress decides for a building now (holds its roof snow or rebuilds a mismatch). At a load the areas'
        /// seasons are not known yet: deciding then read "no area in season", dressed the buildings for summer and back for winter two
        /// seconds later. So a building in an area waits until that area's season is known (<paramref name="areaKnown"/>); a
        /// building in no area waits until every linked area is known (<paramref name="unknownAreas"/> 0). After
        /// <paramref name="waitOver"/> (SeasonWaitPasses) an unknown area decides as before (HoldWinterDress: the weather).</summary>
        public static bool Decides(bool inArea, bool areaKnown, int unknownAreas, bool waitOver)
        {
            if (waitOver)
                return true;
            return inArea ? areaKnown : unknownAreas <= 0;
        }

        /// <summary>The held roof snow: <paramref name="accumulated"/> raised to HoldSnow, never lowered (a snowy roof keeps its snow).
        /// <paramref name="flagTurnsOn"/>: the game's Snow flag was off before (under GameSnowLimit) and is on now: the building needs a
        /// rebuild for its props to follow.</summary>
        public static int Held(int accumulated, out bool flagTurnsOn)
        {
            int a = Math.Max(0, Math.Min(255, accumulated));
            int held = Math.Max(a, HoldSnow);
            flagTurnsOn = a < GameSnowLimit && held >= GameSnowLimit;
            return held;
        }

        /// <summary>The game's Snow flag for a roof snow value (SubObjectSystem.cs:3382).</summary>
        public static bool SnowFlagOn(int accumulated) => accumulated >= GameSnowLimit;

        /// <summary>What a prop does with snow, from its requirement flags (ObjectRequirementElement m_RequireFlags / m_ForbidFlags of the
        /// rows with no requirement entity, ORed): +1 requires snow (the gas heaters, a loaded ski rack), -1 forbids it (parasols, deck
        /// chairs, an empty ski rack), 0 neither. Both bits: 0 (the game never places it; nothing to follow).</summary>
        public static int SnowGate(int requireFlags, int forbidFlags)
        {
            bool req = (requireFlags & SnowFlag) != 0, forbid = (forbidFlags & SnowFlag) != 0;
            return req == forbid ? 0 : req ? 1 : -1;
        }

        /// <summary>A sub-object the game would not place with the flag of now: a snow-forbidding prop while the flag is on, a snow-only
        /// prop while it is off.</summary>
        public static bool Mismatch(int snowGate, bool snowFlag) => snowFlag ? snowGate < 0 : snowGate > 0;

        /// <summary>Whether a building with a mismatch is asked for a rebuild: once per flag state. <paramref name="askedBefore"/>: a rebuild
        /// was asked this load; <paramref name="askedWithFlag"/>: the flag at that ask. A mismatch the rebuild did not fix stays until the
        /// flag changes (no loop; the pass counts it).</summary>
        public static bool AskAgain(bool askedBefore, bool askedWithFlag, bool snowFlag) => !askedBefore || askedWithFlag != snowFlag;

        // ---- patio furniture all year (on purpose: guests use the decks in winter) ------------------------------------------------

        /// <summary>Whether a prop row of one of our buildings stays out all year: it forbids snow (<paramref name="snowGate"/> -1: a parasol,
        /// a deck chair, an outdoor sofa) and is not an empty rack twin (<paramref name="rackTwin"/>: the rack swap needs its forbid).</summary>
        public static bool AllYear(int snowGate, bool rackTwin) => snowGate < 0 && !rackTwin;

        /// <summary>The index after the last row of the group the row at <paramref name="at"/> starts or belongs to: a row inserted there
        /// joins that group (the game reads a group as consecutive rows; a row of the same group further on starts a new, failing group).</summary>
        public static int GroupEnd(IReadOnlyList<int> groups, int at)
        {
            int g = groups[at], i = at + 1;
            while (i < groups.Count && groups[i] == g)
                i++;
            return i;
        }

        /// <summary>One requirement row as the game reads it (ObjectRequirementElement): <see cref="Requirement"/> 0 is Entity.Null (the
        /// flags decide), else an id the owner's placeholder requirements may hold.</summary>
        public struct ReqRow
        {
            public int Requirement, Require, Forbid, Group;
            public bool SelectOnly;
        }

        /// <summary>The game's requirement check of a sub-object prop (CheckRequirements, SubObjectSystem.cs:2094-2143, 1.7.0f1, without
        /// the explicit-row exception): SelectOnly rows skipped, consecutive rows of one group ORed, every group must pass. A row with a
        /// requirement passes when the owner's set holds it (a SelectOnly pick adds it with y 0: "passes"); a flag row passes when
        /// (flags AND (require OR forbid)) == require.</summary>
        public static bool RowsPass(IReadOnlyList<ReqRow> rows, int ownerFlags, ICollection<int> ownerRequirements)
        {
            int group = -1;
            bool pass = true;
            for (int i = 0; i < rows.Count; i++)
            {
                ReqRow r = rows[i];
                if (r.SelectOnly)
                    continue;
                if (r.Group != group)
                {
                    if (!pass)
                        break;
                    group = r.Group;
                    pass = false;
                }
                if (r.Requirement != 0)
                    pass |= ownerRequirements.Contains(r.Requirement);
                else
                    pass |= (ownerFlags & (r.Require | r.Forbid)) == r.Require;
            }
            return pass;
        }

        /// <summary>Whether a building gets one rebuild for its patio furniture: its prefab has all-year rows
        /// (<paramref name="patioRows"/>), none of its sub-objects is such a prop (<paramref name="patioProps"/> 0: an old save, dressed
        /// for winter before the rule), and it was not asked this load (a building whose rows are all random may stay bare: no loop).</summary>
        public static bool PatioRestore(bool patioRows, int patioProps, bool askedThisLoad) => patioRows && patioProps == 0 && !askedThisLoad;

        // ---- the row retrofit -----------------------------------------------------------------------------------------------------

        /// <summary>Our prefabs: every prefab the mod ships has a name that starts with "Ski" (tools/shipped-prefabs.json). A vanilla
        /// building linked to the resort (a hotel, a signature building) keeps the game's own sub-objects as the game placed them.</summary>
        public static bool IsOwnPrefab(string prefabName) =>
            !string.IsNullOrEmpty(prefabName) && prefabName.StartsWith("Ski", StringComparison.Ordinal);

        /// <summary>A row prefab a lift mover drives: any lift type's carrier or its grip (SkiCatalog names; the tram base hosts
        /// SkiTramCabin and SkiTramCarriage as rows).</summary>
        public static bool IsMoverPrefab(string prefabName) =>
            SkiCatalog.ByCarrierPrefab(prefabName) != null || SkiCatalog.ByGripPrefab(prefabName) != null;

        /// <summary>A sub-object stands at its row when it is this close in plan (m): the game places a row exactly; a vanilla snap or a
        /// placement on the terrain moves only the height.</summary>
        public const float MatchToleranceM = 0.5f;

        /// <summary>A placeholder row's variants as the game can place them (SkiSyncCatalog.VariantPlaceable per variant).</summary>
        public enum RowGate : byte
        {
            /// <summary>A direct row, or a placeholder with a variant the game places on any building.</summary>
            Any = 0,
            /// <summary>Every placeable variant shows garbage: placed only on a building with a GarbageProducer (the trash bins).</summary>
            Garbage = 1,
            /// <summary>No variant the mod can show placeable (another fill level, a map feature): never counted.</summary>
            Never = 2,
        }

        /// <summary>The gate of a placeholder row from its variants: <paramref name="anyFree"/> a variant placeable on any building,
        /// <paramref name="anyGarbage"/> a variant placeable only with a GarbageProducer.</summary>
        public static RowGate GateOf(bool anyFree, bool anyGarbage) => anyFree ? RowGate.Any : anyGarbage ? RowGate.Garbage : RowGate.Never;

        /// <summary>One prefab row of a building (Game.Prefabs.SubObject), as the rule needs it.</summary>
        public struct Row
        {
            public int Key;            // the row prefab (a placeholder for a random prop)
            public float2 Xz;          // the row's place in the building's frame (x, z)
            public int Probability;    // m_Probability (100 = always)
            public int Group;          // m_GroupIndex (0 = no random group)
            public int Parent;         // m_ParentIndex (0 = the building's mesh, -1 = the lot; other meshes are skipped)
            public bool Conditional;   // the row prefab, or a variant of it, has a requirement (weather, wealth, ...), or a row Require* flag
            public bool Placement;     // an edge or course placement flag (a net's row)
            public RowGate Gate;       // a placeholder row's variants (Any for a direct row)
            public bool Mover;         // a lift carrier or its grip (the tram's cabins and carriages): a mover drives it off its row
        }

        /// <summary>No placeholder (Have.Alt).</summary>
        public const int NoKey = int.MinValue;

        /// <summary>One sub-object the building has: its prefab (Key), the placeholder row prefab it is a variant of (Alt, NoKey when none)
        /// and its place in the building's frame.</summary>
        public struct Have
        {
            public int Key;
            public int Alt;
            public float2 Xz;
        }

        /// <summary>The row always spawns on this building, so a building that lacks it is old (or lost it to a tool).
        /// <paramref name="garbageProducer"/>: the building has a GarbageProducer (a Garbage row's bins stand).</summary>
        public static bool AlwaysSpawns(in Row r, bool garbageProducer = false) =>
            r.Probability >= 100 && r.Group == 0 && (r.Parent == 0 || r.Parent == -1) && !r.Conditional && !r.Placement &&
            (r.Gate == RowGate.Any || (r.Gate == RowGate.Garbage && garbageProducer));

        /// <summary>The rows of <paramref name="rows"/> that always spawn on this building and have no sub-object of <paramref name="have"/>
        /// with their key (its prefab or its placeholder) within MatchToleranceM. A Mover row (a carrier the shuttle drives along the rope)
        /// matches a sub-object of its key anywhere: its place is the clock's, not the row's. Each sub-object answers one row at most (two
        /// lamps on one spot need two; two cabin rows need two cabins). Returns the count and adds the row indices to <paramref name="missing"/> when it is not null.</summary>
        public static int MissingRows(IReadOnlyList<Row> rows, IReadOnlyList<Have> have, List<int> missing = null, bool garbageProducer = false)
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
                if (!AlwaysSpawns(r, garbageProducer) || !math.all(math.isfinite(r.Xz)))
                    continue;
                bool found = false;
                for (int j = 0; j < n && !found; j++)
                {
                    if (used[j] || (have[j].Key != r.Key && have[j].Alt != r.Key))
                        continue;
                    if (r.Mover || math.lengthsq(have[j].Xz - r.Xz) <= tol2)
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
