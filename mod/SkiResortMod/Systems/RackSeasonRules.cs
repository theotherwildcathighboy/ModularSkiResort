// RackSeasonRules - the pure rules of the season ski racks. Linked into tests/BuildingBatch (RackSeasonTests, RS1-RS6).
//
// The lodges and the stations carry dressing-kit ski racks loaded with skis and boards (SkiDressSkiRack*_<Color>, kit B). Out of season a
// rack full of skis reads wrong. The racks follow the game's own snow rule, the one that puts the parasols away (SeasonDressRules): at
// each game load SkiSeasonDressSystem gives every loaded rack prefab a "requires snow" requirement row and each empty rack prefab a
// "forbids snow" row, and adds to each building prefab an empty rack row of the same frame at the place of each loaded rack row (the
// twin). The game then places exactly one of the two by the building's Snow flag (CheckRequirements, SubObjectSystem.cs:2094-2143,
// 1.7.0f1), and the flag follows the resort's season (the held roof snow). The empty racks are rigid copies of the loaded frames
// (dress_kit.py EMPTY_PROPS), so the frame does not move by a millimeter. Hidden could not do it: SubObjectHiddenSystem strips Hidden
// from every owned object whose owner is not hidden (SubObjectHiddenSystem.cs:133-166).
// - KindOf: the frame of a loaded rack prefab by its name (A-frame or wall rack). The empty racks themselves and every other name: None.
// - EmptyPrefab: the empty rack prefab of a kind.
// - TwinsToAdd: the loaded rack rows of a building prefab without an empty twin of their frame at their place (none on a second pass).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The frame of a loaded ski rack (the empty rack that replaces it out of season).</summary>
    public enum RackKind : byte
    {
        None = 0,
        AFrame = 1,
        Wall = 2,
    }

    public static class RackSeasonRules
    {
        /// <summary>The empty A-frame rack (mesh SkiDressSkiRackEmptyB).</summary>
        public const string EmptyAFrame = "SkiDressSkiRackEmpty";
        /// <summary>The empty wall rack with pegs (mesh SkiDressSkiRackWallEmptyB).</summary>
        public const string EmptyWall = "SkiDressSkiRackWallEmpty";

        /// <summary>The loaded rack prefabs by frame: the object prefab name before "_<Color>" (kit color variants, kit-variants.json).</summary>
        private static readonly string[] AFrameStems = { "SkiDressSkiRack", "SkiDressSkiRackV2", "SkiDressSkiRackV3" };
        private static readonly string[] WallStems = { "SkiDressSkiRackWall", "SkiDressSkiRackWallV2" };

        /// <summary>The color sets of the kit variants (fine_detail.COLOUR_SETS labels).</summary>
        private static readonly string[] Colors = { "Blue", "Green", "Orange", "Red", "Yellow" };

        /// <summary>Every loaded rack prefab name a host can name: each stem with each color (a name the game does not load resolves to
        /// nothing).</summary>
        public static string[] LoadedNames()
        {
            var names = new string[(AFrameStems.Length + WallStems.Length) * Colors.Length];
            int n = 0;
            foreach (string[] stems in new[] { AFrameStems, WallStems })
                foreach (string s in stems)
                    foreach (string c in Colors)
                        names[n++] = s + "_" + c;
            return names;
        }

        /// <summary>The frame of a loaded rack prefab: "&lt;stem&gt;_&lt;Color&gt;" with a stem above. The empty racks, a stem without a
        /// color and every other name: None.</summary>
        public static RackKind KindOf(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return RackKind.None;
            int us = prefabName.LastIndexOf('_');
            if (us <= 0 || us == prefabName.Length - 1)
                return RackKind.None;
            string stem = prefabName.Substring(0, us);
            foreach (string s in AFrameStems)
                if (stem == s)
                    return RackKind.AFrame;
            foreach (string s in WallStems)
                if (stem == s)
                    return RackKind.Wall;
            return RackKind.None;
        }

        /// <summary>The empty rack prefab name of <paramref name="kind"/> (null for None).</summary>
        public static string EmptyPrefab(RackKind kind) =>
            kind == RackKind.AFrame ? EmptyAFrame : kind == RackKind.Wall ? EmptyWall : null;

        /// <summary>A twin stands at its loaded rack's place when it is this close (m): the twin is a copy of the row's position.</summary>
        public const float TwinToleranceM = 0.01f;

        /// <summary>One sub-object row of a building prefab as the twin rule reads it: a loaded rack (Loaded = its frame), an empty rack
        /// (Empty = its frame) or another prop (both None), and the row's position in the building's frame.</summary>
        public struct RackRow
        {
            public RackKind Loaded;
            public RackKind Empty;
            public float3 Pos;
        }

        /// <summary>The indices of the loaded rack rows of <paramref name="rows"/> that have no empty rack row of their frame within
        /// TwinToleranceM (each empty row answers one loaded row). Added to <paramref name="add"/>; returns the count. The patch is
        /// idempotent: rows that already carry their twins give 0.</summary>
        public static int TwinsToAdd(IReadOnlyList<RackRow> rows, List<int> add = null)
        {
            if (rows == null)
                return 0;
            var used = new bool[rows.Count];
            float tol2 = TwinToleranceM * TwinToleranceM;
            int n = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Loaded == RackKind.None || !math.all(math.isfinite(rows[i].Pos)))
                    continue;
                bool twin = false;
                for (int j = 0; j < rows.Count && !twin; j++)
                {
                    if (used[j] || rows[j].Empty != rows[i].Loaded || math.distancesq(rows[j].Pos, rows[i].Pos) > tol2)
                        continue;
                    used[j] = true;
                    twin = true;
                }
                if (twin)
                    continue;
                n++;
                add?.Add(i);
            }
            return n;
        }

        /// <summary>The frame of an empty rack prefab name (None for any other name).</summary>
        public static RackKind EmptyKindOf(string prefabName) =>
            prefabName == EmptyAFrame ? RackKind.AFrame : prefabName == EmptyWall ? RackKind.Wall : RackKind.None;
    }
}
