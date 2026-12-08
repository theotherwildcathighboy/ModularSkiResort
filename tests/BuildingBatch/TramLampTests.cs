// TramLampBackfillRules (r23): old tram stations switched to the floodlights once per load. Test groups:
// - TB1: NeedsTag truth table (an old station is tagged, one with a floodlight or a prefab without the row is not)
// - TB2: the batch per frame (bounded, never negative, never more than pending) and the frames a pass needs
// - TB3: a replay of two loads over a mixed city: load 1 tags the old ones only, load 2 (after the rebuild) tags none (one-time, no saved field)
// - TB4: only our two tram station names count (a lift station or a vanilla building is never touched)
// - TB5: the shipped names are frozen (the rules read the catalog names)

using System;
using SkiResortMod.Systems;

namespace BuildingBatch
{
    internal static class TramLampTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            check(TramLampBackfillRules.NeedsTag(true, 0) && !TramLampBackfillRules.NeedsTag(true, 1) && !TramLampBackfillRules.NeedsTag(true, 16) &&
                  !TramLampBackfillRules.NeedsTag(false, 0) && !TramLampBackfillRules.NeedsTag(false, 3), "TB1",
                  "tag only a station whose prefab has the floodlight row and that owns none");

            check(TramLampBackfillRules.TakeThisFrame(0) == 0 && TramLampBackfillRules.TakeThisFrame(-3) == 0 && TramLampBackfillRules.TakeThisFrame(1) == 1 &&
                  TramLampBackfillRules.TakeThisFrame(100) == TramLampBackfillRules.BatchPerFrame &&
                  TramLampBackfillRules.FramesFor(0) == 0 && TramLampBackfillRules.FramesFor(1) == 1 &&
                  TramLampBackfillRules.FramesFor(TramLampBackfillRules.BatchPerFrame + 1) == 2, "TB2",
                  $"batch per frame {TramLampBackfillRules.BatchPerFrame}: bounded, never above pending; frames for 0 / 1 / batch+1 = 0 / 1 / 2");

            // two loads over 10 stations: 6 old (no floodlight yet), 4 new (floodlights)
            int[] owned = { 0, 0, 16, 0, 0, 16, 16, 0, 16, 0 };
            int tagged1 = 0, frames1 = 0, pending = 0;
            for (int i = 0; i < owned.Length; i++)
                if (TramLampBackfillRules.NeedsTag(true, owned[i])) { pending++; tagged1++; owned[i] = 16; }   // the rebuild gives the 16 floodlights
            while (pending > 0) { pending -= TramLampBackfillRules.TakeThisFrame(pending); frames1++; }
            int tagged2 = 0;
            for (int i = 0; i < owned.Length; i++)
                if (TramLampBackfillRules.NeedsTag(true, owned[i])) tagged2++;
            check(tagged1 == 6 && frames1 == TramLampBackfillRules.FramesFor(6) && tagged2 == 0, "TB3",
                  $"load 1 tags {tagged1} old of 10 in {frames1} frames, load 2 tags {tagged2}");

            check(TramLampBackfillRules.IsStationName("SkiTramBaseStationBuilding") && TramLampBackfillRules.IsStationName("SkiTramTopStationBuilding") &&
                  !TramLampBackfillRules.IsStationName("SkiChairBaseStationBuilding") && !TramLampBackfillRules.IsStationName("") &&
                  !TramLampBackfillRules.IsStationName("skitrambasestationbuilding"), "TB4", "only the two tram station prefab names count");

            check(TramLampBackfillRules.StationNames[0] == SkiCatalog.Names.StationTramBase && TramLampBackfillRules.StationNames[1] == SkiCatalog.Names.StationTramTop &&
                  TramLampBackfillRules.FloodlightName == "SkiPisteFloodlightLow", "TB5", "names equal the catalog's and the shipped floodlight name");
        }
    }
}
