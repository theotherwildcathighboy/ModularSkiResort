// SkiDayTargets - which lodge or bus depot of a ski area one guest goes to, and whether the trip fits into the day (SkiDaySystem's ClaimJob).
// The job adds every target of the area (Add), then asks once (Pick). Pick knows the parking room, the learned trips and trusts (SkiDayWays),
// the line stops and the coach rides. Without a depot it is the nearest road lodge. Pure and Burst-safe.
// Tests: tests/ResortBatch LineStopTests.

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

    /// <summary>The nearest targets of one area for one guest. A mountain lodge, a lodge that takes no guests and one without a position never
    /// count. Start with None.</summary>
    public struct SkiDayTargets
    {
        /// <summary>The nearest road lodge, the nearest road lodge whose lot has room for one more car, and the nearest depot (-1 = none).</summary>
        public int Lodge, FreeLodge, Depot;
        public float LodgeM, FreeLodgeM, DepotM;
        public bool LodgeLine, FreeLodgeLine;
        public float DepotRide;   // SkiDayRules.CoachRideHours of Depot

        public static SkiDayTargets None => new SkiDayTargets
        {
            Lodge = -1, FreeLodge = -1, Depot = -1,
            LodgeM = float.PositiveInfinity, FreeLodgeM = float.PositiveInfinity, DepotM = float.PositiveInfinity,
        };

        /// <summary><paramref name="carFits"/>: the lot has room (read for car guests only). <paramref name="line"/>: a line stop near it.</summary>
        public void Add(int index, bool passes, bool noRoadNeeded, bool isDepot, bool hasPosition, float distanceM, bool carFits, bool line, float coachRide)
        {
            if (!passes || noRoadNeeded || !hasPosition)
                return;
            if (isDepot)
            {
                if (distanceM < DepotM)
                {
                    DepotM = distanceM;
                    Depot = index;
                    DepotRide = coachRide;
                }
                return;
            }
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

        /// <summary>The target of <paramref name="g"/>, in this order:
        /// - The better of the nearest road lodge and the nearest depot (Better).
        /// - When that is a lodge and he comes by car: a space for it. Its own lot, else the better of the next lodge with a space and the
        ///   depot. When all lots are full: the better of the trip without the car and the depot. Who holds a car already can then only go to
        ///   the depot. A depot needs no space at a lodge.
        /// - When the trip does not fit into the day: the other of the two, if that one fits with its honest hours. The plain start trip is far
        ///   too short, and a second choice must not send guests who arrive after closing.</summary>
        public SkiDayPick Pick(in SkiDayGuest g, in SkiDayWays w)
        {
            bool withCar = g.HoldsCar || g.FreeCar;
            SkiDayPick lodge = Option(Lodge, LodgeM, LodgeLine, false, withCar, g, w), depot = Option(Depot, DepotM, false, true, withCar, g, w);
            SkiDayPick best = Better(lodge, depot, withCar, g);
            if (best.Target < 0)
                return best;
            bool byCar = withCar;
            if (best.Class == SkiDayRules.TravelClass.Car && !best.ToDepot)
            {
                if (g.RoomByCar && FreeLodge != Lodge)
                {
                    lodge = Option(FreeLodge, FreeLodgeM, FreeLodgeLine, false, true, g, w);
                    best = Better(lodge, depot, true, g);
                    best.Redirected = true;
                }
                if (!g.RoomByCar || best.Target < 0)
                {
                    if (!g.Room)
                        return NoPick;
                    // No space at any lodge: there without the car, or by car to the depot
                    lodge = g.HoldsCar ? NoPick : Option(Lodge, LodgeM, LodgeLine, false, false, g, w);
                    best = Better(lodge, depot, g.HoldsCar, g);
                    if (best.Target < 0)
                        return new SkiDayPick { Target = -1, NoSpace = true };
                    byCar = best.ToDepot;
                    best.Redirected = best.ToDepot;
                    best.LeavesCar = !best.ToDepot;
                }
            }
            if (!g.Room)
                return NoPick;   // the hill is full
            if (!best.Fits && g.LineRule)
            {
                SkiDayPick other = best.ToDepot ? lodge : depot;
                bool parks = !other.ToDepot && other.Class == SkiDayRules.TravelClass.Car;
                if (parks && g.RoomByCar && FreeLodge != Lodge)
                    other = Option(FreeLodge, FreeLodgeM, FreeLodgeLine, false, true, g, w);
                if (other.Target >= 0 && (!parks || g.RoomByCar) &&
                    SkiDayRules.ClaimFits(g.Now, g.OwnDeadline, g.ClosingFrame, other.HonestHours + other.CoachHours, g.StayHours))
                {
                    // Told from the new target: a lodge beyond walking distance without the car means that it stays at home
                    other.LeavesCar = withCar && !other.ToDepot && other.Class == SkiDayRules.TravelClass.NoCarFar;
                    other.Redirected = withCar && !other.LeavesCar && Lodge >= 0 && LodgeM > SkiDayRules.WalkMaxM && (!g.RoomByCar || FreeLodge != Lodge);
                    byCar = withCar && !other.LeavesCar;
                    other.Fits = true;
                    best = other;
                }
            }
            best.PastLodge = best.ToDepot && !byCar && Lodge >= 0 && LodgeM < DepotM;
            return best;
        }

        private static SkiDayPick NoPick => new SkiDayPick { Target = -1 };

        /// <summary>One target as this guest would travel to it. Target -1: none, out of reach, or too far for a child.</summary>
        private SkiDayPick Option(int target, float distanceM, bool line, bool toDepot, bool withCar, in SkiDayGuest g, in SkiDayWays w)
        {
            if (target < 0 || !SkiDayRules.WithinReach(distanceM, g.ReachKm))
                return NoPick;
            SkiDayRules.TravelClass cls = SkiDayRules.ClassOf(distanceM, g.Child, withCar, false);
            if (cls == SkiDayRules.TravelClass.None)
                return NoPick;
            line = line && g.LineRule && cls == SkiDayRules.TravelClass.NoCarFar;
            SkiDayWay way = line ? w.Line : cls == SkiDayRules.TravelClass.Walk ? w.Walk : cls == SkiDayRules.TravelClass.Car ? w.Car : w.NoCar;
            double hours = way.Hours(distanceM);
            // The start value without a line is far too short. Both sides of the comparison count the honest trip
            double honest = cls == SkiDayRules.TravelClass.NoCarFar && !line ? math.max(hours, w.Line.Hours(distanceM)) : hours;
            double coach = toDepot && g.LineRule ? SkiDayRules.CoachFitHours(DepotRide) : 0.0;
            return new SkiDayPick
            {
                Target = target, DistanceM = distanceM, Class = cls, ToDepot = toDepot, Line = line, Hours = hours + coach, HonestHours = honest, CoachHours = coach,
                Trust = way.Trust,
                Cost = (honest + (toDepot ? SkiDayRules.CoachDayHours(DepotRide) : 0.0)) / way.Trust,
                Fits = SkiDayRules.ClaimFits(g.Now, g.OwnDeadline, g.ClosingFrame, hours + coach, g.StayHours),
            };
        }

        /// <summary>The lodge or the depot: the one with fewer hours for each guest who arrives (the whole trip over the trust, for the depot
        /// with the coach there and back). The depot wins a tie. With the rule off as before: the nearest one, but the depot for a guest
        /// without a car whose nearest lodge is beyond walking distance.</summary>
        private SkiDayPick Better(in SkiDayPick lodge, in SkiDayPick depot, bool withCar, in SkiDayGuest g)
        {
            if (lodge.Target < 0 || depot.Target < 0)
                return depot.Target < 0 ? lodge : depot;
            if (!g.LineRule)
                return SkiDayRules.PreferDepot(withCar, LodgeM, DepotM, g.ReachKm) || depot.DistanceM < lodge.DistanceM ? depot : lodge;
            return lodge.Cost < depot.Cost ? lodge : depot;
        }
    }

    /// <summary>The guest and the area's day, as far as Pick reads them.</summary>
    public struct SkiDayGuest
    {
        public bool Child, HoldsCar, FreeCar;   // HoldsCar: a car parked at his place. FreeCar: the household has one nobody keeps
        public bool Room, RoomByCar;            // the hill has room for one more, and the lots have
        public bool LineRule;                   // SkiDaySystem.m_LineTrustOn: line stops count, and the depot is compared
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
        public bool ToDepot, Line, Fits;
        public bool PastLodge;    // without a car, to a depot past a nearer lodge
        public bool Redirected;   // his lot was full, this target has room
        public bool LeavesCar;    // every lot was full: the car stays at home
        public bool NoSpace;
        public double Hours, CoachHours, Trust, Cost;   // Hours: what the fit check read, CoachHours included
        public double HonestHours;   // the way there as the comparison counts it: never shorter than a trip by line, without a car and beyond 900 m
    }
}
