// BuildingLightRules: the resort buildings' lit night windows (1.1 r23, option B). Test groups:
// - BL1: only our lodges, the school and the patrol buildings get a kind; every other catalog building and vanilla buildings get None
// - BL2: lodge open hours: busy from the claim start to the close + tail, by the guests inside; night floor before and after
// - BL3: the tail and the ramp (21:00 close with a night run)
// - BL4: the roadless cap (hut, summit)
// - BL5: closed (off-season, switched off) and unknown seats
// - BL6: school lesson hours
// - BL7: patrol at night
// - BL8: the lit share the renderer derives (BatchDataHelpers.cs:59-66, 1.7.0f1)
// - BL9: lift stations: lit while the lift runs, around its hours
// Oracles are literal values.

using System;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.BuildingLightRules;

namespace BuildingBatch
{
    internal static class LightTests
    {
        private const double Open = 5.0, Lifts = 8.0, Close = 16.5, NightClose = 21.0;

        private static int T(BuildingLightKind k, double h, double close = Close, bool open = true, int inside = 50, int seats = 100) =>
            R.TargetPresence(k, h, Open, Lifts, close, open, inside, seats);

        public static void Run(Func<bool, string, string, bool> check)
        {
            // BL1: who is touched
            check(R.KindOf("SkiAFrameDayLodge") == BuildingLightKind.Lodge && R.KindOf("SkiLodgeMid") == BuildingLightKind.Lodge &&
                  R.KindOf("SkiLodgeGrand") == BuildingLightKind.Lodge, "BL1", "A-frame, chalet and grand lodge are lodges");
            check(R.KindOf("SkiLodgeHut") == BuildingLightKind.RoadlessLodge && R.KindOf("SkiLodgeSummit") == BuildingLightKind.RoadlessLodge,
                  "BL1b", "hut and summit lodge are roadless lodges (capped)");
            check(R.KindOf("SkiSchool") == BuildingLightKind.School && R.KindOf("SkiPatrolHut") == BuildingLightKind.Patrol &&
                  R.KindOf("SkiPatrolHQ") == BuildingLightKind.Patrol, "BL1c", "school, patrol hut and HQ");
            int covered = 0;
            foreach (LodgeDef l in SkiCatalog.Lodges)
                covered += R.KindOf(l.Prefab) != BuildingLightKind.None ? 1 : 0;
            foreach (PatrolDef p in SkiCatalog.Patrols)
                covered += R.KindOf(p.Prefab) == BuildingLightKind.Patrol ? 1 : 0;
            check(covered == SkiCatalog.Lodges.Count + SkiCatalog.Patrols.Count && covered == 7, "BL1d",
                  "every catalog lodge row and patrol row has a kind (5 + 2)");
            bool othersNone = true;
            foreach (StationDef s in SkiCatalog.Stations)
                othersNone &= R.KindOf(s.Prefab) == BuildingLightKind.None;
            foreach (string n in new[] { "SkiBusDepot", "SkiBusStation", "SkiResortGate", "SkiResortGateAngled", "CommercialHigh01", "ParkingLot01", "FireStation01",
                                         "EU_ResidentialLowHouse01", "", null })
                othersNone &= R.KindOf(n) == BuildingLightKind.None;
            check(othersNone, "BL1e", "stations (lit by their own census pass, BL9), the depot, the gate and vanilla buildings: None by name");
            check(R.TargetPresence(BuildingLightKind.None, 20.0, Open, Lifts, Close, true, 50, 100) == -1, "BL1f", "None returns -1 (no write)");

            // BL2: lodge open hours and guests
            check(T(BuildingLightKind.Lodge, 4.99) == R.NightFloor && T(BuildingLightKind.Lodge, 0.0) == R.NightFloor, "BL2",
                  "before 05:00: the night floor 16");
            check(T(BuildingLightKind.Lodge, 5.0, inside: 0) == 64 && T(BuildingLightKind.Lodge, 12.0, inside: 100) == 255 &&
                  T(BuildingLightKind.Lodge, 12.0, inside: 50) == 160 && T(BuildingLightKind.Lodge, 12.0, inside: 400) == 255, "BL2b",
                  "open: 64 empty, 160 half full (64 + 95.5 rounds to 160), 255 full and over");
            check(T(BuildingLightKind.Lodge, 17.49, inside: 30) == 121, "BL2c", "16:30 close + 1 h tail: still busy at 17:29 (64 + 191 x 0.3 = 121)");

            // BL3: tail and ramp
            check(T(BuildingLightKind.Lodge, 17.5, inside: 100) == 255 && T(BuildingLightKind.Lodge, 18.0, inside: 100) == 136 &&
                  T(BuildingLightKind.Lodge, 18.5, inside: 100) == R.NightFloor, "BL3",
                  "ramp from 17:30: 255, halfway 136 (255 - 239 / 2 rounds to 136), floor at 18:30");
            check(T(BuildingLightKind.Lodge, 21.9, NightClose, inside: 80) == 217 && T(BuildingLightKind.Lodge, 22.5, NightClose, inside: 80) == 116 &&
                  T(BuildingLightKind.Lodge, 23.0, NightClose, inside: 80) == R.NightFloor, "BL3b",
                  "night run (close 21:00): busy to 22:00, half down at 22:30 (116.5 rounds to even), floor at 23:00");
            bool monotone = true;
            int prev = 256;
            for (double h = 17.5; h <= 18.6; h += 0.05)
            {
                int v = T(BuildingLightKind.Lodge, h, inside: 100);
                monotone &= v <= prev && v >= R.NightFloor;
                prev = v;
            }
            check(monotone, "BL3c", "the ramp never rises and never drops under the floor");

            // BL4: roadless cap
            check(T(BuildingLightKind.RoadlessLodge, 12.0, inside: 100) == R.RoadlessCap && T(BuildingLightKind.RoadlessLodge, 12.0, inside: 20) == 102 &&
                  T(BuildingLightKind.RoadlessLodge, 18.0, inside: 100) == 88 && T(BuildingLightKind.RoadlessLodge, 2.0) == R.NightFloor, "BL4",
                  "hut / summit: at most 160, 102 at 20 % (64 + 38.2), the ramp from the cap (88 halfway), the floor at night");

            // BL5: closed, unknown seats
            check(T(BuildingLightKind.Lodge, 12.0, open: false, inside: 100) == R.NightFloor &&
                  T(BuildingLightKind.RoadlessLodge, 20.0, open: false) == R.NightFloor, "BL5", "off-season or switched off: the floor all day");
            check(R.Busy(-1, 100) == 160 && R.Busy(10, 0) == 160 && R.Busy(10, -1) == 160 && R.Busy(0, 100) == 64, "BL5b",
                  "seats or inside unknown: half full (160); known and empty: 64");
            check(T(BuildingLightKind.Lodge, double.NaN) == R.NightFloor, "BL5c", "NaN hour reads midnight: the floor");

            // BL6: school
            check(T(BuildingLightKind.School, 7.99) == 0 && T(BuildingLightKind.School, 8.0) == R.SchoolOpen && T(BuildingLightKind.School, 16.49) == 160 &&
                  T(BuildingLightKind.School, 16.5) == 0 && T(BuildingLightKind.School, 20.5, NightClose) == 160 && T(BuildingLightKind.School, 21.0, NightClose) == 0,
                  "BL6", "school: 160 from the lifts' opening to their close (21:00 with a night run), 0 otherwise");
            check(T(BuildingLightKind.School, 12.0, open: false) == 0, "BL6b", "school off-season: 0");

            // BL7: patrol
            check(T(BuildingLightKind.Patrol, 2.0) == 255 && T(BuildingLightKind.Patrol, 22.0) == 255 && T(BuildingLightKind.Patrol, 12.0, inside: -1, seats: -1) == 255,
                  "BL7", "patrol: 255 at every hour (on duty), seats not needed");
            check(T(BuildingLightKind.Patrol, 22.0, open: false) == R.NightFloor, "BL7b", "patrol switched off: the floor");

            // BL10: the grooming shed and the pump house
            check(R.KindOf("SkiGroomingShed") == BuildingLightKind.Operations && R.KindOf("SkiPumpHouse") == BuildingLightKind.Operations, "BL10",
                  "the grooming shed and the pump house are operations buildings");
            check(R.KindOf("SkiAvalancheCannon") == BuildingLightKind.None, "BL10", "an avalanche cannon has no windows");
            bool allLit = true;
            for (double h = 0.0; h < 24.0; h += 0.25)
                allLit &= T(BuildingLightKind.Operations, h, inside: -1, seats: -1) == 255 && R.LitShare(T(BuildingLightKind.Operations, h)) > 0.999;
            check(allLit, "BL10b", "every window of them is lit at every hour");
            check(T(BuildingLightKind.Operations, 22.0, open: false) == R.NightFloor, "BL10c", "switched off: the floor");

            // BL9: lift stations, lit while the lift runs, from half an hour before the lifts open to half an hour after the close
            check(T(BuildingLightKind.Station, 7.49) == 0 && T(BuildingLightKind.Station, 7.5) == R.StationOpen &&
                  T(BuildingLightKind.Station, 16.99) == R.StationOpen && T(BuildingLightKind.Station, 17.0) == 0, "BL9",
                  "station: 224 from 07:30 (lifts 08:00) to 17:00 (close 16:30), 0 (y 0.2) outside");
            check(T(BuildingLightKind.Station, 21.49, NightClose) == R.StationOpen && T(BuildingLightKind.Station, 21.5, NightClose) == 0, "BL9b",
                  "station of a night run area: lit to 21:30");
            check(T(BuildingLightKind.Station, 12.0, open: false) == 0 && T(BuildingLightKind.Station, 18.0, open: false) == 0 &&
                  T(BuildingLightKind.Station, 12.0, inside: -1, seats: -1) == R.StationOpen, "BL9c",
                  "a station whose lift does not run (closed by the player, the season, no power) stays at 0; seats not needed");
            check(R.LitShare(R.StationOpen) > 0.85 && R.LitShare(R.StationOpen) < 0.95, "BL9d", "a running station hall: about 9 rooms in 10 lit");

            // BL8: lit share
            check(Math.Abs(R.LitShare(0) - 0.2) < 1e-6 && Math.Abs(R.LitShare(255) - 1.0) < 1e-6 && Math.Abs(R.LitShare(R.NightFloor) - 0.250) < 1e-3 &&
                  Math.Abs(R.LitShare(64) - 0.401) < 1e-3 && Math.Abs(R.LitShare(300) - 1.0) < 1e-6, "BL8",
                  "y = 0.2 + p x 0.8 / 255: 0.2, 0.25 floor, 0.40 empty open lodge, 1.0 full (clamped)");
        }
    }
}
