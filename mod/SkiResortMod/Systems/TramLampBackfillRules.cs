// TramLampBackfillRules - the pure part of TramLampBackfillSystem (r23). Tram stations placed before 1.1 keep their 16 vanilla park
// lamps until the game rebuilds their sub-objects (SubObjectSystem reconciles on Updated / Deleted only, Game.Objects/SubObjectSystem.cs
// in the 1.7.0f1 decompile). New stations get SkiPisteFloodlightLow from their prefab rows (r21/looks). The backfill tags each old
// station Updated once per load. Host tests: BuildingBatch TB1-TB5. No saved field, no layout change.

using System;

namespace SkiResortMod.Systems
{
    internal static class TramLampBackfillRules
    {
        /// <summary>The floodlight prefab the station rows carry since r21 (the shipped name, frozen).</summary>
        internal const string FloodlightName = "SkiPisteFloodlightLow";

        /// <summary>The two tram station prefabs (SkiCatalog.Names.StationTramBase / StationTramTop, shipped names, frozen).</summary>
        internal static readonly string[] StationNames = { "SkiTramBaseStationBuilding", "SkiTramTopStationBuilding" };

        /// <summary>Stations tagged per frame. A tag makes SubObjectSystem rebuild one building's sub-objects, so a big city spreads them.</summary>
        internal const int BatchPerFrame = 4;

        /// <summary>A station needs the tag when its prefab rows have the floodlight and it owns none yet. A station that already has one
        /// (a new one, or one rebuilt by a move) is left alone, so the pass is one-time without a saved field.</summary>
        internal static bool NeedsTag(bool prefabHasFloodlightRow, int ownedFloodlights) => prefabHasFloodlightRow && ownedFloodlights == 0;

        /// <summary>How many of <paramref name="pending"/> stations to tag this frame.</summary>
        internal static int TakeThisFrame(int pending) => Math.Max(0, Math.Min(pending, BatchPerFrame));

        /// <summary>Frames the pass needs for <paramref name="stations"/> tags (0 for none).</summary>
        internal static int FramesFor(int stations) => stations <= 0 ? 0 : (stations + BatchPerFrame - 1) / BatchPerFrame;

        internal static bool IsStationName(string name)
        {
            for (int i = 0; i < StationNames.Length; i++)
                if (string.Equals(StationNames[i], name, StringComparison.Ordinal))
                    return true;
            return false;
        }
    }
}
