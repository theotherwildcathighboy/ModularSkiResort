// RackSeasonRules - the pure rules of the summer ski racks. Linked into tests/BuildingBatch (RackSeasonTests, RS1-RS5).
//
// The lodges and the stations carry dressing-kit ski racks loaded with skis and boards (SkiDressSkiRack*_<Color>, kit B). Out of season a
// rack full of skis reads wrong. SkiRackSeasonSystem then hides each loaded rack (Game.Tools.Hidden, not saved) and stands the empty rack of
// the same frame in its place (a never-saved prop). The empty racks are rigid copies of the loaded frames (dress_kit.py EMPTY_PROPS, R0 / W0),
// so the frame does not move by a millimeter. The saved objects never change: an old save keeps its racks, and a load shows them loaded
// until the first pass.
// - KindOf: the frame of a loaded rack prefab by its name (A-frame or wall rack). The empty racks themselves and every other name: None.
// - EmptyPrefab: the empty rack prefab of a kind.
// - ShowEmpty: the season of one rack. The owner building's ski area decides (OffSeasonStaffSystem.IsOffSeason: no open run for 12 game
//   hours). A rack whose building is in no ski area follows the whole resort: empty only when every known area is off-season.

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
        /// <summary>The empty A-frame rack (dress_kit R0, mesh SkiDressSkiRackEmptyB).</summary>
        public const string EmptyAFrame = "SkiDressSkiRackEmpty";
        /// <summary>The empty wall rack with pegs (dress_kit W0, mesh SkiDressSkiRackWallEmptyB).</summary>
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

        /// <summary>Whether a rack shows its empty frame. <paramref name="inArea"/>: the owner building belongs to a ski area whose season is
        /// known; then <paramref name="areaOff"/> decides. Otherwise the resort decides: empty only when <paramref name="knownAreas"/> &gt; 0
        /// and all of them are off-season (<paramref name="offAreas"/> == knownAreas). Nothing known: loaded (the shipped look).</summary>
        public static bool ShowEmpty(bool inArea, bool areaOff, int knownAreas, int offAreas)
        {
            if (inArea)
                return areaOff;
            return knownAreas > 0 && offAreas >= knownAreas;
        }
    }
}
