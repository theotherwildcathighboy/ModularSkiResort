// SkiDayTargets - which lodge of a ski area one guest goes to, and whether the trip fits into the day (SkiDaySystem's ClaimJob).
// The job adds every lodge of the area (Add), then asks once (Pick). Pick knows the parking room, the learned trips and trusts (SkiDayWays)
// and the line stops. The Ski Bus's guests are planned apart (SkiBusPlanRules). Pure and Burst-safe. Tests: tests/ResortBatch LineStopTests.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What one ski area has learned about one way to travel: the trip time and the trust. LineShare is above 0 only for a lodge with
    /// a line stop near it (SkiDayRules.LineHours).</summary>
    public struct SkiDayWay
    {
        public double FixedHours, KmPerHour, Trust, LineShare;

        public double Hours(double distanceM) => SkiDayRules.LineHours(distanceM, FixedHours, KmPerHour, LineShare);
    }

    /// <summary>The four ways of an area. The job works them out once per pass, so no guest copies a track.</summary>
    public struct SkiDayWays
    {
        public SkiDayWay Walk, Car, NoCar, Line;

        public static SkiDayWays Of(in SkiDayRules.ClassTrack walk, in SkiDayRules.ClassTrack car, in SkiDayRules.ClassTrack noCar) => new SkiDayWays
        {
            Walk = Plain(SkiDayRules.TravelClass.Walk, walk),
            Car = Plain(SkiDayRules.TravelClass.Car, car),
            NoCar = Plain(SkiDayRules.TravelClass.NoCarFar, noCar),
            Line = new SkiDayWay
            {
                FixedHours = noCar.LineFixedHours, KmPerHour = noCar.LineKmPerHour, Trust = SkiDayRules.LineConfidence(noCar), LineShare = noCar.LineStartShare,
            },
        };

        private static SkiDayWay Plain(SkiDayRules.TravelClass c, in SkiDayRules.ClassTrack t)
            => new SkiDayWay { FixedHours = t.FixedHours, KmPerHour = t.RideKmPerHour, Trust = SkiDayRules.Confidence(c, t) };
    }

    /// <summary>The nearest targets of one area for one guest. A mountain lodge, a lodge that takes no guests, a Ski Bus Stop and one without a
    /// position never count. Start with None.</summary>
    public struct SkiDayTargets
    {
        /// <summary>The nearest road lodge, and the nearest road lodge whose lot has room for one more car (-1 = none).</summary>
        public int Lodge, FreeLodge;
        public float LodgeM, FreeLodgeM;
        public bool LodgeLine, FreeLodgeLine;

        public static SkiDayTargets None => new SkiDayTargets
        {
            Lodge = -1, FreeLodge = -1, LodgeM = float.PositiveInfinity, FreeLodgeM = float.PositiveInfinity,
        };

        /// <summary><paramref name="carFits"/>: the lot has room (read for car guests only). <paramref name="line"/>: a line stop near it.</summary>
        public void Add(int index, bool passes, bool noRoadNeeded, bool hasPosition, float distanceM, bool carFits, bool line)
        {
            if (!passes || noRoadNeeded || !hasPosition)
                return;
            if (distanceM < LodgeM)
            {
                LodgeM = distanceM;
                Lodge = index;
                LodgeLine = line;
            }
            if (carFits && distanceM < FreeLodgeM)
            {
                FreeLodgeM = distanceM;
                FreeLodge = index;
                FreeLodgeLine = line;
            }
        }

        /// <summary>The nearest road lodge. By car a space for it too: the next lodge with a space, and when all lots are full the trip without the
        /// car. Who holds a car already finds no space then.</summary>
        public SkiDayPick Pick(in SkiDayGuest g, in SkiDayWays w)
        {
            SkiDayPick best = Option(Lodge, LodgeM, LodgeLine, g.HoldsCar || g.FreeCar, g, w);
            if (best.Target >= 0 && best.Class == SkiDayRules.TravelClass.Car)
            {
                if (g.RoomByCar && FreeLodge != Lodge)
                {
                    best = Option(FreeLodge, FreeLodgeM, FreeLodgeLine, true, g, w);
                    best.Redirected = true;
                }
                if (g.Room && (!g.RoomByCar || best.Target < 0))
                {
                    best = g.HoldsCar ? NoPick : Option(Lodge, LodgeM, LodgeLine, false, g, w);
                    if (best.Target < 0)
                        return new SkiDayPick { Target = -1, NoSpace = true };
                    best.LeavesCar = true;
                }
            }
            return g.Room ? best : NoPick;   // else the hill is full
        }

        private static SkiDayPick NoPick => new SkiDayPick { Target = -1 };

        /// <summary>One target as this guest would travel to it. Target -1: none, out of reach, or too far for a child.</summary>
        private SkiDayPick Option(int target, float distanceM, bool line, bool withCar, in SkiDayGuest g, in SkiDayWays w)
        {
            if (target < 0 || !SkiDayRules.WithinReach(distanceM, g.ReachKm))
                return NoPick;
            SkiDayRules.TravelClass cls = SkiDayRules.ClassOf(distanceM, g.Child, withCar, false);
            if (cls == SkiDayRules.TravelClass.None)
                return NoPick;
            line = line && g.LineRule && cls == SkiDayRules.TravelClass.NoCarFar;
            SkiDayWay way = line ? w.Line : cls == SkiDayRules.TravelClass.Walk ? w.Walk : cls == SkiDayRules.TravelClass.Car ? w.Car : w.NoCar;
            double hours = way.Hours(distanceM);
            return new SkiDayPick
            {
                Target = target, DistanceM = distanceM, Class = cls, Line = line, Hours = hours, Trust = way.Trust,
                Fits = SkiDayRules.ClaimFits(g.Now, g.OwnDeadline, g.ClosingFrame, hours, g.StayHours),
            };
        }

    }

    /// <summary>The guest and the area's day, as far as Pick reads them.</summary>
    public struct SkiDayGuest
    {
        public bool Child, HoldsCar, FreeCar;   // HoldsCar: a car parked at his place. FreeCar: the household has one nobody keeps
        public bool Room, RoomByCar;            // the hill has room for one more, and the lots have
        public bool LineRule;                   // SkiDaySystem.m_LineTrustOn: line stops count
        public int ReachKm;
        public uint Now, OwnDeadline, ClosingFrame;
        public double StayHours;
    }

    /// <summary>Pick's answer. Target -1 = no ski day in this area (NoSpace: only for want of a parking space).</summary>
    public struct SkiDayPick
    {
        public int Target;
        public float DistanceM;
        public SkiDayRules.TravelClass Class;
        public bool Line, Fits;
        public bool Redirected;   // his lot was full, this target has room
        public bool LeavesCar;    // every lot was full: the car stays at home
        public bool NoSpace;
        public double Hours, Trust;   // Hours: what the fit check read
    }
}
