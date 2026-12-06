// Tests for the pure SkiParkingRules (P1, P3-P10; T353b PT-park). Oracles are literal hand values (the comments show the arithmetic).
//
// Not testable headless (ECS): the census job, the lane walk, the garage walk.

using System;
using SkiResortMod.Systems;
using V = SkiResortMod.Systems.ParkingLaneVerdict;

namespace ResortBatch
{
    public static class ParkingTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            Constants(check);
            RootAndRestriction(check);
            Lanes(check);
            Garages(check);
            LacksParking(check);
            Reachable(check);
            RadiusFromWalkCost(check);
            GarageMeasure(check);
            Badges(check);
        }

        // PT-park (T353b): the trail map's P badge: from 10 spaces; P$ when half or more of the spaces charge a fee.
        private static void Badges(Func<bool, string, string, bool> check)
        {
            const string w = "parking PT-park (the trail map badge)";
            check(SkiParkingRules.MinLotSpaces == 10 && !SkiParkingRules.HasBadge(9) && SkiParkingRules.HasBadge(10), w, "a badge from 10 spaces (9 no, 10 yes)");
            check(SkiParkingRules.IsPaid(5, 10) && !SkiParkingRules.IsPaid(4, 10) && SkiParkingRules.IsPaid(10, 10) && !SkiParkingRules.IsPaid(0, 10) && !SkiParkingRules.IsPaid(0, 0),
                  w, "P$ from half the spaces with a fee: 5 of 10 yes, 4 of 10 no, 10 of 10 yes, none no, an empty group no");
        }

        // P8: the radius is the largest round 100 m whose walk (x 1.3 detour) costs a mid tourist at most half the tourist budget.
        private static void RadiusFromWalkCost(Func<bool, string, string, bool> check)
        {
            const string w = "parking P8 (radius from the walk cost)";
            check(Math.Abs(SkiParkingRules.WalkSpeedMs - 1.6666666f) < 1e-5f, w, "walk speed 6 km/h = 1.667 m/s, got " + SkiParkingRules.WalkSpeedMs);
            // 5 x (4 - 3.75 x 128 / 255) = 5 x (4 - 1.882353) = 10.588235
            check(Math.Abs(SkiParkingRules.MidTimeWeight - 10.588235f) < 1e-4f, w, "mid time weight 10.588, got " + SkiParkingRules.MidTimeWeight);
            check(SkiParkingRules.TouristMaxCost == 8500f, w, "tourist budget 17,000 x 64 / 128 = 8,500, got " + SkiParkingRules.TouristMaxCost);
            // 100 m at time 10, comfort 2: (100 / 1.6667 x 10 + 100 x 0.01 x 2) x 0.75 = (600 + 2) x 0.75 = 451.5
            float c100 = SkiParkingRules.WalkCost(100f, 10f, 2f);
            check(Math.Abs(c100 - 451.5f) < 0.05f, w, "WalkCost(100, 10, 2) = 451.5, got " + c100);
            check(SkiParkingRules.WalkCost(0f, 10f, 2f) == 0f, w, "WalkCost(0) = 0");
            check(float.IsNaN(SkiParkingRules.WalkCost(-1f, 10f, 2f)) && float.IsNaN(SkiParkingRules.WalkCost(float.NaN, 10f, 2f)), w,
                  "WalkCost of a negative or NaN length is NaN");
            // 600 m x 1.3 = 780 m: (780 / 1.6667 x 10.588 + 780 x 0.02) x 0.75 = (4955.3 + 15.6) x 0.75 = 3728.2
            float c600 = SkiParkingRules.MidWalkCost(SkiParkingRules.RadiusM);
            check(Math.Abs(c600 - 3728.2f) < 1f, w, "MidWalkCost(600) = 3,728, got " + c600);
            check(c600 <= SkiParkingRules.TouristMaxCost / 2f, w, $"the radius's walk {c600:F0} is at most half the budget");
            // 700 m x 1.3 = 910 m: (910 / 1.6667 x 10.588 + 18.2) x 0.75 = 4349.5 > 4,250
            float c700 = SkiParkingRules.MidWalkCost(SkiParkingRules.RadiusM + 100f);
            check(c700 > SkiParkingRules.TouristMaxCost / 2f, w, $"100 m more ({c700:F0}) is over half the budget: the radius is the largest round 100 m");
            check(SkiParkingRules.RadiusM % 100f == 0f, w, "the radius is a round 100 m");
        }

        // P9: the rule considers a parking hall within RadiusM + FacilityReachM of its center. It measures each garage lane at its own curve.
        private static void GarageMeasure(Func<bool, string, string, bool> check)
        {
            const string w = "parking P9 (garage entrance distance)";
            check(SkiParkingRules.FacilityReachM == 250f, w, "FacilityReachM 250");
            check(SkiParkingRules.FacilityNear(850f), w, "center at 850 m: looked at (bound inclusive)");
            check(!SkiParkingRules.FacilityNear(850.01f), w, "center at 850.01 m: not looked at");
            check(!SkiParkingRules.FacilityNear(float.NaN), w, "NaN center: not looked at");
            check(SkiParkingRules.GarageDistance(true, 580f, 700f) == 580f, w, "entrance lane at 580 m counts, though the center is at 700 m");
            check(SkiParkingRules.GarageDistance(false, 0f, 700f) == 700f, w, "no curve: the center");
            check(SkiParkingRules.ClassifyGarage(0x100u, 1, 40, SkiParkingRules.GarageDistance(true, 580f, 700f), false) == V.Count, w,
                  "a big hall with its entrance inside the radius counts");
        }

        private static void Reachable(Func<bool, string, string, bool> check)
        {
            const string w = "parking P7 (a lot with no road)";
            // (root, building on the chain has a road, lane on a net edge, LaneConnection.m_StartLane set)
            check(SkiParkingRules.SpaceReachable(ParkingRoot.Street, false, true, false), w, "street, no building");
            check(SkiParkingRules.SpaceReachable(ParkingRoot.ParkingBuilding, true, false, true), w, "lot on a road");
            check(!SkiParkingRules.SpaceReachable(ParkingRoot.ParkingBuilding, false, false, true), w,
                  "lot building with no road: a lane link alone does not open it");
            check(!SkiParkingRules.SpaceReachable(ParkingRoot.OtherBuilding, false, false, true), w, "other building with no road");
            check(SkiParkingRules.SpaceReachable(ParkingRoot.OtherBuilding, true, false, false), w, "a shop's lot on a road");

            // P10 (2026-11-08 probe): lots with no Building on the chain. Parking Lot Tool: stall decal > carrier with
            // CarParkingFacility > lot area with CarParkingFacility. Placemaker: stall decal > carrier with CarParkingFacility.
            // Both stall lanes carry LaneConnection.m_StartLane (the road lane the game linked).
            const string w10 = "parking P10 (a lot with no building)";
            check(SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(true, false, false), false, false, true), w10,
                  "Parking Lot Tool / Placemaker stall linked to a road lane counts");
            check(!SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(true, false, false), false, false, false), w10,
                  "a stall the game linked to no road lane does not count");
            check(SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(false, false, false), false, false, true), w10,
                  "a decal stall on a bare owner (no facility) linked to a road lane counts");
            check(!SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(false, false, false), false, false, false), w10,
                  "a free-standing decal stall with no road link does not count (was counted as street before)");
            check(SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(true, false, true), false, true, false), w10,
                  "a parking lane on a lot's own net edge is on the road");
            check(!SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(true, true, false), false, false, true), w10,
                  "a vanilla lot building with no road stays unreachable, whatever its lanes link to");
            check(!SkiParkingRules.SpaceReachable(SkiParkingRules.RootOf(false, true, false), false, false, true), w10,
                  "a house's private drive with no road stays unreachable");
        }

        private static void Constants(Func<bool, string, string, bool> check)
        {
            const string w = "parking P1";
            check(SkiParkingRules.RadiusM == 600f, w, "RadiusM " + SkiParkingRules.RadiusM);
            check(SkiParkingRules.BackstopTicks == 256, w, "BackstopTicks " + SkiParkingRules.BackstopTicks);
            check(SkiParkingRules.SignatureTicks == 16, w, "SignatureTicks " + SkiParkingRules.SignatureTicks);
            check(SkiParkingRules.MaxOwnerDepth == 8, w, "MaxOwnerDepth " + SkiParkingRules.MaxOwnerDepth);
            check(SkiParkingRules.LaneFlagVirtual == 0x200u, w, "LaneFlagVirtual 0x" + SkiParkingRules.LaneFlagVirtual.ToString("X"));
            check(SkiParkingRules.LaneFlagParkingDisabled == 0x2000u, w,
                  "LaneFlagParkingDisabled 0x" + SkiParkingRules.LaneFlagParkingDisabled.ToString("X"));
            check(SkiParkingRules.LaneFlagSpecialVehicles == 0x10000u, w,
                  "LaneFlagSpecialVehicles 0x" + SkiParkingRules.LaneFlagSpecialVehicles.ToString("X"));
            check(SkiParkingRules.LaneFlagAllowEnterExit == 0xC000u, w,
                  "LaneFlagAllowEnterExit 0x" + SkiParkingRules.LaneFlagAllowEnterExit.ToString("X"));
            check(SkiParkingRules.ConnFlagDisabled == 0x4000u, w, "ConnFlagDisabled 0x" + SkiParkingRules.ConnFlagDisabled.ToString("X"));
            check(SkiParkingRules.ConnFlagAllowEnterExit == 0x18000u, w,
                  "ConnFlagAllowEnterExit 0x" + SkiParkingRules.ConnFlagAllowEnterExit.ToString("X"));
            check(SkiParkingRules.RoadTypeCar == 1, w, "RoadTypeCar " + SkiParkingRules.RoadTypeCar);

            check((int)V.Count == 0, w, "ParkingLaneVerdict.Count 0");
            check((int)V.TooFar == 1, w, "ParkingLaneVerdict.TooFar 1");
            check((int)V.Virtual == 2, w, "ParkingLaneVerdict.Virtual 2");
            check((int)V.Service == 3, w, "ParkingLaneVerdict.Service 3");
            check((int)V.NotCar == 4, w, "ParkingLaneVerdict.NotCar 4");
            check((int)V.Private == 5, w, "ParkingLaneVerdict.Private 5");
            check((int)V.Closed == 6, w, "ParkingLaneVerdict.Closed 6");
            check((int)V.NoSlots == 7, w, "ParkingLaneVerdict.NoSlots 7");
            check((int)ParkingRoot.Street == 0, w, "ParkingRoot.Street 0");
            check((int)ParkingRoot.ParkingBuilding == 1, w, "ParkingRoot.ParkingBuilding 1");
            check((int)ParkingRoot.OtherBuilding == 2, w, "ParkingRoot.OtherBuilding 2");
            check((int)ParkingRoot.Lot == 3, w, "ParkingRoot.Lot 3");
        }

        private static void RootAndRestriction(Func<bool, string, string, bool> check)
        {
            const string w = "parking P3";
            // (parking facility on the chain, building on the chain, lane on a net edge)
            RootCase(check, w, false, false, true, ParkingRoot.Street);
            RootCase(check, w, true, true, false, ParkingRoot.ParkingBuilding);
            RootCase(check, w, true, true, true, ParkingRoot.ParkingBuilding);
            RootCase(check, w, false, true, false, ParkingRoot.OtherBuilding);
            RootCase(check, w, false, true, true, ParkingRoot.OtherBuilding);
            RootCase(check, w, true, false, false, ParkingRoot.Lot);   // Parking Lot Tool / Placemaker stall (was ParkingBuilding)
            RootCase(check, w, true, false, true, ParkingRoot.Lot);
            RootCase(check, w, false, false, false, ParkingRoot.Lot);  // a decal stall on a bare owner (was Street)

            RestrictedCase(check, w, false, false, 0x0u, 0xC000u, false, "street");
            RestrictedCase(check, w, true, true, 0x0u, 0xC000u, false, "our sign or lodge");
            RestrictedCase(check, w, true, false, 0xC000u, 0xC000u, false, "public lot: both flags");
            RestrictedCase(check, w, true, false, 0xC040u, 0xC000u, false, "other bits ignored");
            RestrictedCase(check, w, true, false, 0x4000u, 0xC000u, true, "enter only");
            RestrictedCase(check, w, true, false, 0x8000u, 0xC000u, true, "exit only");
            RestrictedCase(check, w, true, false, 0x0u, 0xC000u, true, "no allow flag");
            RestrictedCase(check, w, true, false, 0x18000u, 0x18000u, false, "garage, both flags");
            RestrictedCase(check, w, true, false, 0x8000u, 0x18000u, true, "garage, enter only");
        }

        private static void RootCase(Func<bool, string, string, bool> check, string w, bool parking, bool building, bool onNetEdge,
                                     ParkingRoot expected)
        {
            ParkingRoot r = SkiParkingRules.RootOf(parking, building, onNetEdge);
            check(r == expected, w, $"RootOf({parking}, {building}, {onNetEdge}) = {r}, expected {expected}");
        }

        private static void RestrictedCase(Func<bool, string, string, bool> check, string w, bool has, bool ours, uint flags,
                                           uint mask, bool expected, string label)
        {
            bool r = SkiParkingRules.IsRestricted(has, ours, flags, mask);
            check(r == expected, w, $"IsRestricted({has}, {ours}, 0x{flags:X}, 0x{mask:X}) = {r}, expected {expected} ({label})");
        }

        private static void Lanes(Func<bool, string, string, bool> check)
        {
            const string w = "parking P4";
            LaneCase(check, w, 0x40u, 1, 5.5f, 120f, false, V.Count, "right-side street lane");
            LaneCase(check, w, 0x40u, 1, 5.5f, 600f, false, V.Count, "bound inclusive");
            LaneCase(check, w, 0x40u, 1, 5.5f, 450f, false, V.Count, "a lot down the road at 450 m (the old 300 m radius missed it)");
            LaneCase(check, w, 0x40u, 1, 5.5f, 600.01f, false, V.TooFar, "beyond 600 m");
            LaneCase(check, w, 0x40u, 1, 5.5f, float.NaN, false, V.TooFar, "NaN distance");
            LaneCase(check, w, 0x200u, 1, 0f, 10f, false, V.Virtual, "gravel / alley boarding lane");
            LaneCase(check, w, 0x2200u, 1, 5.5f, 10f, false, V.Virtual, "virtual before closed");
            LaneCase(check, w, 0x10000u, 1, 5.5f, 10f, false, V.Service, "special vehicles");
            LaneCase(check, w, 0x0u, 0x10, 1.2f, 10f, false, V.NotCar, "bicycle only");
            LaneCase(check, w, 0x0u, 0x11, 5.5f, 10f, false, V.Count, "car and bicycle");
            LaneCase(check, w, 0x0u, 1, 5.5f, 10f, true, V.Private, "restricted");
            LaneCase(check, w, 0x2000u, 1, 5.5f, 10f, true, V.Private, "private before closed");
            LaneCase(check, w, 0x2000u, 1, 5.5f, 10f, false, V.Closed, "parking disabled");
            LaneCase(check, w, 0x0u, 1, 0f, 10f, false, V.NoSlots, "slot interval 0");
            LaneCase(check, w, 0x0u, 1, float.NaN, 10f, false, V.NoSlots, "slot interval NaN");
            // One two-fault row per neighboring pair, so every swap of the order fails.
            // Only the DUMP's not-counted buckets depend on the order. Car spaces do not.
            LaneCase(check, w, 0x200u, 1, 5.5f, 600.01f, false, V.TooFar, "too far before virtual");
            LaneCase(check, w, 0x10200u, 1, 5.5f, 10f, false, V.Virtual, "virtual before service");
            LaneCase(check, w, 0x10000u, 0x10, 5.5f, 10f, false, V.Service, "service before not-car");
            LaneCase(check, w, 0x0u, 0x10, 5.5f, 10f, true, V.NotCar, "not-car before private");
            LaneCase(check, w, 0x2000u, 1, 0f, 10f, false, V.Closed, "closed before no slots");
        }

        private static void LaneCase(Func<bool, string, string, bool> check, string w, uint flags, byte roadTypes, float interval,
                                     float d, bool restricted, V expected, string label)
        {
            V v = SkiParkingRules.ClassifyLane(flags, roadTypes, interval, d, restricted);
            check(v == expected, w, $"ClassifyLane(0x{flags:X}, 0x{roadTypes:X}, {interval}, {d}, {restricted}) = {v}, expected {expected} ({label})");
        }

        private static void Garages(Func<bool, string, string, bool> check)
        {
            const string w = "parking P5";
            GarageCase(check, w, 0x100u, 1, 40, 250f, false, V.Count, "parking hall in reach");
            GarageCase(check, w, 0x100u, 1, 40, 601f, false, V.TooFar, "beyond 600 m");
            GarageCase(check, w, 0x100u, 0x10, 40, 10f, false, V.NotCar, "bicycle only");
            GarageCase(check, w, 0x100u, 1, 40, 10f, true, V.Private, "restricted");
            GarageCase(check, w, 0x4100u, 1, 40, 10f, false, V.Closed, "disabled");
            GarageCase(check, w, 0x100u, 1, 0, 10f, false, V.NoSlots, "capacity 0");
            // The order, one row per neighboring pair
            GarageCase(check, w, 0x4100u, 0x10, 0, 601f, true, V.TooFar, "too far before everything");
            GarageCase(check, w, 0x4100u, 0x10, 0, 10f, true, V.NotCar, "not-car before private");
            GarageCase(check, w, 0x4100u, 1, 0, 10f, true, V.Private, "private before closed");
            GarageCase(check, w, 0x4100u, 1, 0, 10f, false, V.Closed, "closed before no slots");
        }

        private static void GarageCase(Func<bool, string, string, bool> check, string w, uint flags, byte roadTypes, int capacity,
                                       float d, bool restricted, V expected, string label)
        {
            V v = SkiParkingRules.ClassifyGarage(flags, roadTypes, capacity, d, restricted);
            check(v == expected, w, $"ClassifyGarage(0x{flags:X}, 0x{roadTypes:X}, {capacity}, {d}, {restricted}) = {v}, expected {expected} ({label})");
        }

        private static void LacksParking(Func<bool, string, string, bool> check)
        {
            const string w = "parking P6";
            LacksCase(check, w, true, true, true, 0, true);
            LacksCase(check, w, true, true, true, 1, false);
            LacksCase(check, w, true, true, false, 0, false);
            LacksCase(check, w, true, false, true, 0, false);
            LacksCase(check, w, false, true, true, 0, false);
        }

        private static void LacksCase(Func<bool, string, string, bool> check, string w, bool on, bool target, bool done, int spaces,
                                      bool expected)
        {
            bool r = SkiParkingRules.LodgeLacksParking(on, target, done, spaces);
            check(r == expected, w, $"LodgeLacksParking({on}, {target}, {done}, {spaces}) = {r}, expected {expected}");
        }
    }
}
