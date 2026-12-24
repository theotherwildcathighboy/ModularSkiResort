// LineStopTests - tests for tests/ResortBatch: guests without a car and a lodge with a line stop near it (SkiDayRules.LineConfidence,
// LineTripHours, LineServes), the target the claim job picks (SkiDayTargets.Pick: lodge, depot, parking, fit), the coach hours, and the parking
// term beside a depot (ParksGuests). A `public static class LineStopTests` with `Run(check)`. Program.Main calls it. LS-1..LS-11.

using System;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using D = SkiResortMod.Systems.SkiDayRules;
using TC = SkiResortMod.Systems.SkiDayRules.TravelClass;

namespace ResortBatch
{
    public static class LineStopTests
    {
        private const uint Now = 1000000u;
        private static readonly D.TripKnobs K = D.DefaultTripKnobs();

        private static string S(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        private static bool Near(double a, double b, double by = 1e-9) => Math.Abs(a - b) < by;
        private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        private static uint After(double hours) => Now + (uint)Math.Round(hours * D.FramesPerHour);

        public static void Run(Func<bool, string, string, bool> check)
        {
            NoLineAsBefore(check);
            Trust(check);
            OwnCounts(check);
            StartTrip(check);
            Learns(check);
            Expected(check);
            AsBefore(check);
            Depot(check);
            DepotByCar(check);
            DepotFit(check);
            SecondChoice(check);
            PassSale(check);
            Coach(check);
            Serves(check);
            Parking(check);
            Sources(check);
        }

        /// <summary>Guests who all need <paramref name="fixedHours"/> and ride at <paramref name="speed"/>, from 1 to 6 km.</summary>
        private static D.ClassTrack Taught(TC c, int guests, double fixedHours, double speed, bool line = false)
        {
            D.ClassTrack t = D.NewTrack(c);
            for (int i = 0; i < guests; i++)
            {
                double m = c == TC.Walk ? 300.0 + 600.0 * (i % 7) / 6.0 : 1000.0 + 5000.0 * (i % 11) / 10.0;
                D.LearnTrip(ref t, m, Now, After(fixedHours + m / 1000.0 * 1.3 / speed), line);
                D.RecordOutcome(ref t, true, line);
            }
            D.FitTrip(ref t, c, default, K);
            return t;
        }

        /// <summary>The fit as it was before lodges with a line stop had start values of their own, word for word.</summary>
        private static void FitBefore(in D.TripSums m, TC c, out double fixedHours, out double speed)
        {
            fixedHours = 0.0;
            speed = D.StartSpeedOf(c);
            if (!(m.Guests > 0.0))
                return;
            double start = 1.0 / D.StartSpeedOf(c), least = 1.0 / D.MaxSpeedOf(c), most = 1.0 / D.FloorOf(c, K);
            double late = m.Hours - start * m.Km, lateKm = m.KmHours - start * m.KmKm;
            double n = m.Guests + D.TripStartGuests, kk = m.KmKm + D.TripStartSpread, det = n * kk - m.Km * m.Km;
            double part = (late * kk - m.Km * lateKm) / det, perKm = start + (n * lateKm - m.Km * late) / det;
            if (perKm < least || perKm > most)
            {
                perKm = Math.Max(least, Math.Min(most, perKm));
                part = (m.Hours - perKm * m.Km) / n;
            }
            if (part < 0.0)
            {
                part = 0.0;
                perKm = m.KmKm > 0.0 ? Math.Max(least, Math.Min(most, start + lateKm / (m.KmKm * (1.0 + D.TripStartGuests / m.Guests)))) : start;
            }
            fixedHours = Math.Min(part, D.TripFixedMax);
            speed = 1.0 / perKm;
        }

        private static void NoLineAsBefore(Func<bool, string, string, bool> check)
        {
            var random = new Random(333);
            int fits = 0, trips = 0, trust = 0, clamped = 0, straight = 0;
            for (int i = 0; i < 6000; i++)
            {
                TC c = (TC)(i % 3);
                D.ClassTrack t = D.NewTrack(c);
                int guests = random.Next(0, 40);
                double part = random.NextDouble() * (i % 4 == 0 ? 0.0 : 9.0), speed = Math.Pow(10.0, random.NextDouble() * 2.6 - 1.6), a = 0.0, f = 0.0;
                for (int g = 0; g < guests; g++)
                {
                    double m = 100.0 + 6900.0 * random.NextDouble();
                    D.LearnTrip(ref t, m, Now, After(part * random.NextDouble() + m / 1000.0 * 1.3 / speed + 0.01));
                    bool came = random.Next(3) > 0;
                    D.RecordOutcome(ref t, came);
                    a += came ? 1.0 : 0.0;
                    f += came ? 0.0 : 1.0;
                }
                D.FitTrip(ref t, c, default, K);
                FitBefore(t.TripsToday, c, out double fixedHours, out double kmPerHour);
                fits += Same(t.FixedHours, fixedHours) && Same(t.RideKmPerHour, kmPerHour) ? 0 : 1;
                clamped += Near(kmPerHour, D.MaxSpeedOf(c)) || Near(kmPerHour, D.MinSpeedOf(c)) ? 1 : 0;
                straight += guests > 0 && fixedHours == 0.0 ? 1 : 0;
                double at = 7000.0 * random.NextDouble();
                trips += Same(D.TripHours(at, t), at / 1000.0 * 1.3 / kmPerHour + fixedHours) && Same(D.ExpectedHours(at, t, false), D.TripHours(at, t)) ? 0 : 1;
                double prior = c == TC.NoCarFar ? 0.1 : 1.0, before = Math.Max(0.1, Math.Min(1.0, (a + 4.0 * prior) / (a + f + 4.0)));
                trust += Same(D.Confidence(c, t), before) ? 0 : 1;
            }
            check(fits == 0 && trips == 0 && trust == 0, "LS-1 without a line stop every learned trip time and trust is the same number as before", $"{fits} fits, {trips} trips, {trust} trusts differ");
            check(clamped > 100 && straight > 100, "LS-1 the comparison also reached the speed limits and the fit without a fixed part", $"{clamped}, {straight}");
            D.ClassTrack far = D.NewTrack(TC.NoCarFar);
            check(Near(D.Confidence(TC.NoCarFar, far), 0.1, 1e-15) && Near(D.TripHours(3000.0, far), 3.25), "LS-1 the start without a line: 0.1, and 3 km in 3.25 h", "");
        }

        private static void Trust(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            check(D.LineConfidence(t) == 0.5, "LS-2 a line stop near the lodge starts at 0.5", S(D.LineConfidence(t)));
            bool falls = true;
            double last = 0.5;
            int floorAt = 0;
            for (int i = 1; i <= 20; i++)
            {
                D.RecordOutcome(ref t, false, true);
                double c = D.LineConfidence(t);
                falls &= c <= last;
                last = c;
                if (floorAt == 0 && Near(c, 0.1, 1e-12))
                    floorAt = i;
            }
            check(falls && floorAt == 16 && last == 0.1, "LS-2 failed trips bring it back to 0.1, after 16 in a row", $"at {floorAt}, last {S(last)}");
            t = D.NewTrack(TC.NoCarFar);
            for (int i = 0; i < 400; i++)
                D.RecordOutcome(ref t, i % 5 != 0, true);
            check(Near(D.LineConfidence(t), 0.8, 0.01) && D.Confidence(TC.NoCarFar, t) == 0.1, "LS-2 after many trips the arrivals decide, not the start",
                  $"{S(D.LineConfidence(t))}, {S(D.Confidence(TC.NoCarFar, t))}");
        }

        /// <summary>The start trip against the trips the mod learned in two cities with working lines (medians at 1.5 and 3 km: 5.9 and 6.9 hours with a
        /// subway, 6.6 and 8.5 in the other city).</summary>
        private static void StartTrip(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            check(Near(D.LineTripHours(1500.0, t), 5.3) && Near(D.LineTripHours(3000.0, t), 6.6) && D.LineTripHours(4000.0, t) < 7.5 && D.LineTripHours(5000.0, t) == 8.0 && D.LineTripHours(7000.0, t) == 8.0,
                  "LS-3 the start trip with a line: 1.5 km 5.3 h, 3 km 6.6 h, 8 h at most", $"{S(D.LineTripHours(1500.0, t))}, {S(D.LineTripHours(3000.0, t))}, {S(D.LineTripHours(5000.0, t))}");
            check(D.LineTripHours(1500.0, t) < 5.9 && D.LineTripHours(1500.0, t) > 0.8 * 5.9 && D.LineTripHours(3000.0, t) < 6.9 && D.LineTripHours(3000.0, t) > 0.8 * 6.9,
                  "LS-3 a little under the measured trips of the better city, never far under", "");
            bool all = true;
            for (int m = 100; m <= 12000; m += 100)
                all &= D.ClaimFits(Now, After(11.5), After(11.5), D.LineTripHours(m, t)) && D.ClaimFits(Now, After(10.0), After(10.0), D.LineTripHours(m, t));
            check(all, "LS-3 at 05:00 the start trip fits up to the farthest reach, with a closing at 16:30 and at 15:00", "");
            // The limit goes with the start: many trips of 14 hours count in full, and the hours grow with the distance at every step
            D.ClassTrack slow = D.NewTrack(TC.NoCarFar);
            bool grows = true;
            for (int i = 0; i < 300; i++)
            {
                D.LearnTrip(ref slow, 6000.0 + i % 3 * 500.0, Now, After(14.0), true);
                D.FitTrip(ref slow, TC.NoCarFar, default, K);
                for (int m = 500; m <= 12000; m += 500)
                    grows &= D.LineTripHours(m, slow) >= D.LineTripHours(m - 500, slow) - 1e-9;
            }
            check(grows && D.LineTripHours(6500.0, slow) > 13.0, "LS-3 learned long trips are not cut", S(D.LineTripHours(6500.0, slow)));
            check(double.IsPositiveInfinity(D.LineTripHours(double.NaN, t)) && double.IsPositiveInfinity(D.LineTripHours(-1.0, t)), "LS-3 a bad distance never fits", "");
        }

        private static void Learns(Func<bool, string, string, bool> check)
        {
            foreach ((double part, double speed) in new[] { (1.5, 4.0), (4.8, 2.4), (4.1, 0.46), (0.0, 2.0) })
            {
                D.ClassTrack t = Taught(TC.NoCarFar, 400, part, speed, true);
                double worst = 0.0;
                for (double m = 1000.0; m <= 6000.0; m += 500.0)
                    worst = Math.Max(worst, Math.Abs(D.LineTripHours(m, t) - (part + m / 1000.0 * 1.3 / speed)));
                check(worst < 0.35, $"LS-4 what the hill has learned takes the place of the start: {S(part)} h, {S(speed)} km an hour", "off by " + S(worst) + " h");
            }
            D.ClassTrack one = Taught(TC.NoCarFar, 1, 9.0, 1.0, true);
            check(D.LineTripHours(1000.0, one) > D.LineTripHours(1000.0, D.NewTrack(TC.NoCarFar)) && D.LineTripHours(1000.0, one) < 7.0, "LS-4 one slow guest moves the start a little",
                  S(D.LineTripHours(1000.0, one)));
            D.ClassTrack car = Taught(TC.Car, 50, 3.0, 1.0);
            check(car.LineFixedHours == D.StartFixedLine && car.LineKmPerHour == D.StartSpeedLine, "LS-4 only the class without a car learns it", "");
        }

        /// <summary>A guest on the road teaches only when he is later than his claim expected.</summary>
        private static void Expected(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            check(D.LearnTripBound(ref t, 2000.0, Now, After(4.0), true) == D.BoundLearn.AlreadyMet && D.LearnTripBound(ref t, 2000.0, Now, After(4.0)) == D.BoundLearn.Longer,
                  "LS-5 4 hours for 2 km are late without a line and not with one", "");
            check(D.LearnTripBound(ref t, 2000.0, Now, After(6.0), true) == D.BoundLearn.Longer, "LS-5 6 hours are late with a line too", "");
            D.TripSums road = default;
            t = D.NewTrack(TC.NoCarFar);
            D.CountOnRoad(ref road, t, 2000.0, Now, After(4.0), true);
            double early = road.Guests;
            D.CountOnRoad(ref road, t, 2000.0, Now, After(6.0), true);
            check(early == 0.0 && road.Guests == 1.0, "LS-5 the same for a guest still on the road", "");
        }

        /// <summary>A line drawn during play starts fresh, whatever the trips before it did, and deleting and drawing it again changes nothing.</summary>
        private static void OwnCounts(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            for (int i = 0; i < 40; i++)
            {
                D.RecordOutcome(ref t, i % 10 == 0);
                D.LearnTripBound(ref t, 3000.0, Now, After(15.0));
            }
            D.FitTrip(ref t, TC.NoCarFar, default, K);
            check(D.LineConfidence(t) == 0.5 && Near(D.LineTripHours(3000.0, t), 6.6) && D.TripHours(3000.0, t) > 12.0,
                  "LS-2 4 of 40 arrived before the line was there: the line starts at 0.5 and 6.6 h", $"{S(D.LineConfidence(t))}, {S(D.LineTripHours(3000.0, t))}");
            double plain = D.Confidence(TC.NoCarFar, t), plainHours = D.TripHours(3000.0, t);
            for (int i = 0; i < 30; i++)
            {
                D.RecordOutcome(ref t, false, true);
                D.LearnTripBound(ref t, 3000.0, Now, After(12.0), true);
            }
            D.FitTrip(ref t, TC.NoCarFar, default, K);
            check(D.LineConfidence(t) == 0.1 && D.LineTripHours(3000.0, t) > 10.0 && Same(D.Confidence(TC.NoCarFar, t), plain) && Same(D.TripHours(3000.0, t), plainHours),
                  "LS-2 a bad line is judged by its own guests, and the plain trips keep their numbers", S(D.LineConfidence(t)));
            // The line is gone for ten days. Guests go on without it, and some are refused for time
            for (int day = 0; day < 10; day++)
            {
                for (int i = 0; i < 25; i++)
                    D.RecordOutcome(ref t, i % 10 == 0);
                D.EndTripDay(ref t, TC.NoCarFar, true, K);
            }
            check(D.LineConfidence(t) == 0.1 && D.LineTripHours(3000.0, t) > 10.0, "LS-2 drawn again it has the trust it lost, no fresh start", S(D.LineConfidence(t)));
            for (int day = 0; day < 4; day++)
            {
                for (int i = 0; i < 40; i++)
                    D.RecordOutcome(ref t, true, true);
                D.EndTripDay(ref t, TC.NoCarFar, false, K);
            }
            check(D.LineConfidence(t) > 0.9, "LS-2 good days win it back", S(D.LineConfidence(t)));
        }

        private struct Place { public bool Passes, NoRoad, Depot, Position, CarFits, Line; public float M, Ride; }

        private static SkiDayPick Choose(Place[] places, in SkiDayGuest g, in D.ClassTrack walk, in D.ClassTrack car, in D.ClassTrack noCar)
        {
            SkiDayTargets near = SkiDayTargets.None;
            for (int i = 0; i < places.Length; i++)
                near.Add(i, places[i].Passes, places[i].NoRoad, places[i].Depot, places[i].Position, places[i].M, places[i].CarFits, places[i].Line, places[i].Ride);
            return near.Pick(g, SkiDayWays.Of(walk, car, noCar));
        }

        private static Place Lodge(double m, bool line = false, bool carFits = true)
            => new Place { Passes = true, Position = true, M = (float)m, Line = line, CarFits = carFits };

        private static Place Depot(double m, double toLodgeM)
            => new Place { Passes = true, Position = true, Depot = true, M = (float)m, CarFits = true, Ride = (float)D.CoachRideHours(toLodgeM) };

        /// <summary>A guest at 05:00 with a closing at 16:30.</summary>
        private static SkiDayGuest Guest(bool freeCar = false, bool holdsCar = false, bool child = false, double hoursLeft = 11.5, bool room = true, bool lots = true)
            => new SkiDayGuest
            {
                Child = child, HoldsCar = holdsCar, FreeCar = freeCar, Room = room, RoomByCar = room && lots, LineRule = true, ReachKm = 7, Now = Now,
                OwnDeadline = After(hoursLeft), ClosingFrame = After(hoursLeft), StayHours = K.StayHours,
            };

        /// <summary>The claim job's pick as it was before a line stop or a depot trip counted: nearest target, class, parking, fit.</summary>
        private static SkiDayPick PickBefore(Place[] places, in SkiDayGuest g, D.ClassTrack[] tracks)
        {
            int reachKm = g.ReachKm;
            int Nearest(bool withCar, bool needRoom, out float m, out bool past)
            {
                m = float.PositiveInfinity;
                past = false;
                int best = -1, depot = -1;
                float lodgeM = float.PositiveInfinity, depotM = float.PositiveInfinity;
                for (int i = 0; i < places.Length; i++)
                {
                    if (!places[i].Passes || places[i].NoRoad || (needRoom && !places[i].CarFits) || !places[i].Position)
                        continue;
                    if (places[i].Depot && places[i].M < depotM)
                    {
                        depotM = places[i].M;
                        depot = i;
                    }
                    if (!places[i].Depot && places[i].M < lodgeM)
                        lodgeM = places[i].M;
                    if (places[i].M < m)
                    {
                        m = places[i].M;
                        best = i;
                    }
                }
                if (depot >= 0 && depot != best && D.PreferDepot(withCar, lodgeM, depotM, reachKm))
                {
                    m = depotM;
                    past = true;
                    return depot;
                }
                return best;
            }
            var none = new SkiDayPick { Target = -1 };
            int li = Nearest(g.HoldsCar || g.FreeCar, false, out float d, out bool pastLodge);
            if (li < 0 || !D.WithinReach(d, g.ReachKm))
                return none;
            TC cls = D.ClassOf(d, g.Child, g.HoldsCar, g.FreeCar);
            if (cls == TC.None)
                return none;
            bool redirected = false, lotsFull = false;
            if (!(cls == TC.Car ? g.RoomByCar : g.Room))
            {
                if (cls != TC.Car || !g.Room)
                    return none;
                lotsFull = true;
            }
            else if (cls == TC.Car && !places[li].CarFits)
            {
                int alt = Nearest(true, true, out float d2, out bool past2);
                TC cls2 = alt >= 0 ? D.ClassOf(d2, g.Child, g.HoldsCar, g.FreeCar) : TC.None;
                if (alt < 0 || !D.WithinReach(d2, g.ReachKm) || cls2 == TC.None)
                    lotsFull = true;
                else
                {
                    (li, d, pastLodge, cls) = (alt, d2, past2, cls2);
                    redirected = true;
                }
            }
            if (lotsFull)
            {
                li = g.HoldsCar ? -1 : Nearest(false, false, out d, out pastLodge);
                cls = li >= 0 && D.WithinReach(d, g.ReachKm) ? D.ClassOf(d, g.Child, false, false) : TC.None;
                if (cls == TC.None)
                    return new SkiDayPick { Target = -1, NoSpace = true };
            }
            double hours = D.TripHours(d, tracks[(int)cls]);
            return new SkiDayPick
            {
                Target = li, DistanceM = d, Class = cls, ToDepot = places[li].Depot, PastLodge = pastLodge, Redirected = redirected, LeavesCar = lotsFull,
                Hours = hours, Trust = D.Confidence(cls, tracks[(int)cls]), Fits = D.ClaimFits(g.Now, g.OwnDeadline, g.ClosingFrame, hours, g.StayHours),
            };
        }

        private static bool SamePick(in SkiDayPick a, in SkiDayPick b)
            => a.Target == b.Target && a.NoSpace == b.NoSpace && (a.Target < 0 ||
               (a.DistanceM == b.DistanceM && a.Class == b.Class && a.ToDepot == b.ToDepot && !a.Line && a.PastLodge == b.PastLodge && a.Redirected == b.Redirected &&
                a.LeavesCar == b.LeavesCar && Same(a.Hours, b.Hours) && Same(a.Trust, b.Trust) && a.Fits == b.Fits));

        /// <summary>Without a line stop and a depot every guest gets the same target, class, hours and trust as before. With the switch off that
        /// holds with depots and line stops too, but for the car guests whom full lots kept from a depot.</summary>
        private static void AsBefore(Func<bool, string, string, bool> check)
        {
            var random = new Random(334);
            int differ = 0, off = 0, offSeen = 0, found = 0, redirected = 0, leaves = 0, refused = 0, late = 0, past = 0;
            for (int i = 0; i < 40000; i++)
            {
                D.ClassTrack[] tracks = new D.ClassTrack[3];
                for (int c = 0; c < 3; c++)
                {
                    tracks[c] = D.NewTrack((TC)c);
                    for (int n = random.Next(0, 6); n > 0; n--)
                    {
                        D.LearnTrip(ref tracks[c], 300.0 + 6000.0 * random.NextDouble(), Now, After(0.5 + 9.0 * random.NextDouble()));
                        D.RecordOutcome(ref tracks[c], random.Next(2) == 0);
                    }
                    D.FitTrip(ref tracks[c], (TC)c, default, K);
                }
                bool depots = i % 2 == 1;
                var places = new Place[random.Next(1, 6)];
                for (int p = 0; p < places.Length; p++)
                {
                    bool depot = depots && random.Next(3) == 0;
                    places[p] = new Place
                    {
                        Passes = random.Next(8) > 0, NoRoad = !depot && random.Next(8) == 0, Depot = depot, Position = random.Next(20) > 0,
                        CarFits = depot || random.Next(3) > 0, Line = depots && random.Next(2) == 0, M = (float)(9000.0 * random.NextDouble() * random.NextDouble()), Ride = depot ? 1.5f : 0f,
                    };
                }
                bool holds = random.Next(4) == 0, child = random.Next(6) == 0;
                SkiDayGuest g = Guest(!holds && !child && random.Next(2) == 0, holds, child, 3.0 + 14.0 * random.NextDouble(), random.Next(10) > 0, random.Next(4) > 0);
                g.LineRule = !depots;
                SkiDayPick now = Choose(places, g, tracks[0], tracks[1], tracks[2]), was = PickBefore(places, g, tracks);
                if (!depots)
                {
                    differ += SamePick(now, was) ? 0 : 1;
                    found += now.Target >= 0 ? 1 : 0;
                    redirected += now.Redirected ? 1 : 0;
                    leaves += now.LeavesCar ? 1 : 0;
                    refused += now.NoSpace ? 1 : 0;
                    late += now.Target >= 0 && !now.Fits ? 1 : 0;
                }
                else if (g.RoomByCar == g.Room || now.Class != TC.Car)
                {
                    bool parkingCase = g.RoomByCar != g.Room && (g.HoldsCar || g.FreeCar);
                    off += parkingCase || SamePick(now, was) ? 0 : 1;
                    offSeen += parkingCase ? 0 : 1;
                    past += now.PastLodge ? 1 : 0;
                }
            }
            check(differ == 0, "LS-6 no line stop and no depot: every pick is the one from before", differ + " differ");
            check(found > 5000 && redirected > 200 && leaves > 200 && refused > 50 && late > 500, "LS-6 the comparison reached every branch", $"{found}, {redirected}, {leaves}, {refused}, {late}");
            check(off == 0 && offSeen > 10000 && past > 200, "LS-6 the switch off: also with depots and line stops", $"{off} of {offSeen} differ, {past} past a lodge");
        }

        private static void Depot(Func<bool, string, string, bool> check)
        {
            D.ClassTrack walk = D.NewTrack(TC.Walk), car = D.NewTrack(TC.Car), start = D.NewTrack(TC.NoCarFar), good = Taught(TC.NoCarFar, 400, 1.5, 4.0, true);
            // The depot from the guest's home, the coach from the depot to the hill
            SkiDayPick Go(D.ClassTrack noCar, SkiDayGuest g, params Place[] places) => Choose(places, g, walk, car, noCar);
            check(!Go(good, Guest(), Lodge(6500.0, true), Depot(600.0, 7000.0)).ToDepot, "LS-6 a depot near home with a far coach ride loses to a good line", "");
            check(Go(start, Guest(), Lodge(6500.0, true), Depot(600.0, 7000.0)).ToDepot, "LS-6 the same depot wins while the line is not known to be good", "");
            SkiDayPick p = Go(good, Guest(), Lodge(6500.0), Depot(600.0, 7000.0));
            check(p.ToDepot && p.PastLodge == false && p.Trust == 1.0, "LS-6 and against a lodge that no line serves, whatever the hours: 1 in 10 arrive there", S(p.Trust));
            check(Go(start, Guest(), Lodge(1500.0), Depot(850.0, 6900.0)).ToDepot, "LS-6 a lodge without a line is quicker, but the depot has ten times its trust", "");
            check(!Go(start, Guest(), Lodge(1200.0, true), Depot(4000.0, 4500.0)).ToDepot && !Go(start, Guest(), Lodge(1200.0), Depot(4000.0, 4500.0)).ToDepot,
                  "LS-6 a depot on the far side of town loses to the lodge", "");
            p = Go(good, Guest(child: true), Lodge(3500.0, true), Depot(600.0, 3000.0));
            check(p.ToDepot && p.Class == TC.Walk, "LS-6 a child cannot go to a far lodge: the depot", "");
            check(Go(good, Guest(), Lodge(7001.0, true), Depot(600.0, 7000.0)).ToDepot && Go(good, Guest(), Depot(600.0, 1000.0)).ToDepot, "LS-6 the lodge out of reach, or none: the depot", "");
            check(!Go(start, Guest(), Lodge(3500.0), Depot(7001.0, 1000.0)).ToDepot, "LS-6 the depot out of reach: the lodge", "");
            p = Go(start, Guest(), Lodge(3500.0), Depot(3600.0, 200.0));
            check(!p.ToDepot && p.Class == TC.NoCarFar, "LS-6 a depot farther than the lodge helps nobody", "");
            // more coach ride never makes the depot better
            bool order = true, was = true;
            for (double ride = 0.0; ride <= 20000.0; ride += 250.0)
            {
                bool now = Go(good, Guest(), Lodge(5000.0, true), Depot(600.0, ride)).ToDepot;
                order &= was || !now;
                was = now;
            }
            check(order && !was, "LS-6 a longer coach ride only ever turns guests to the lodge", "");
            p = Go(start, Guest(), Lodge(2000.0, true));
            check(p.Line && p.Trust == 0.5 && Near(p.Hours, D.LineTripHours(2000.0, start)) && !Go(start, Guest(), Lodge(800.0, true)).Line && !Go(start, Guest(freeCar: true), Lodge(2000.0, true)).Line,
                  "LS-6 a line stop counts only for a guest without a car who cannot walk", "");
        }

        /// <summary>A guest with a car compares the drive with the depot, and a depot needs no space at a lodge.</summary>
        private static void DepotByCar(Func<bool, string, string, bool> check)
        {
            D.ClassTrack walk = D.NewTrack(TC.Walk), start = D.NewTrack(TC.NoCarFar), quick = D.NewTrack(TC.Car), jam = Taught(TC.Car, 400, 6.0, 0.8);
            SkiDayPick p = Choose(new[] { Lodge(4000.0), Depot(600.0, 4000.0) }, Guest(freeCar: true), walk, quick, start);
            check(!p.ToDepot && p.Class == TC.Car, "LS-6 by car: the drive to the lodge beats a nearer depot", "");
            check(Choose(new[] { Lodge(4000.0), Depot(600.0, 4000.0) }, Guest(freeCar: true), walk, jam, start).ToDepot, "LS-6 by car in a jammed city: the depot", "");
            p = Choose(new[] { Lodge(12000.0), Depot(3000.0, 9000.0) }, Guest(holdsCar: true), walk, quick, start);
            check(p.ToDepot && p.Class == TC.Car, "LS-6 the lodge out of reach: by car to the depot", "");
            p = Choose(new[] { Lodge(12000.0, carFits: false), Depot(3000.0, 9000.0) }, Guest(holdsCar: true, lots: false), walk, quick, start);
            check(p.ToDepot && p.Class == TC.Car && !p.LeavesCar, "LS-6 full lots at the lodge do not stop a car guest on the way to a depot", "");
            check(Choose(new[] { Lodge(12000.0, carFits: false), Depot(3000.0, 9000.0) }, Guest(holdsCar: true, room: false), walk, quick, start).Target < 0, "LS-6 a full hill does", "");
            p = Choose(new[] { Lodge(4000.0, carFits: false), Depot(3000.0, 4000.0) }, Guest(holdsCar: true, lots: false), walk, quick, start);
            check(p.ToDepot && p.Redirected, "LS-6 the lots at the lodge are full: a guest who holds a car drives to the depot", "");
            check(Choose(new[] { Lodge(4000.0, carFits: false) }, Guest(holdsCar: true, lots: false), walk, quick, start).NoSpace, "LS-6 without a depot he finds no space, as before", "");
            p = Choose(new[] { Lodge(4000.0, true, false), Depot(6900.0, 6900.0) }, Guest(freeCar: true, lots: false), walk, jam, start);
            check(!p.ToDepot && p.LeavesCar && p.Line && p.Class == TC.NoCarFar, "LS-6 a car at home stays there when the line is the better way", "");
        }

        /// <summary>No coach carries guests yet, so only the way to the depot has to fit. A target that does not fit gives way to the other.</summary>
        private static void DepotFit(Func<bool, string, string, bool> check)
        {
            D.ClassTrack walk = D.NewTrack(TC.Walk), car = D.NewTrack(TC.Car), start = D.NewTrack(TC.NoCarFar);
            SkiDayPick p = Choose(new[] { Depot(600.0, 11000.0) }, Guest(), walk, car, start);
            check(p.ToDepot && p.Fits && Near(p.Hours, D.TripHours(600.0, walk)), "LS-7 a depot 11 km from its hill still gets guests", S(p.Hours));
            // By car: the lodge is the better pick, and in the afternoon only the depot is near enough
            Place[] both = { Lodge(6500.0), Depot(950.0, 6000.0) };
            p = Choose(both, Guest(freeCar: true, hoursLeft: 5.0), walk, car, start);
            check(!Choose(both, Guest(freeCar: true), walk, car, start).ToDepot && p.ToDepot && p.Fits, "LS-7 the lodge does not fit any more: the depot", "");
            // A slow walk to the depot (4 h) and a quick drive: with the jam the depot wins, but only the drive fits
            D.ClassTrack slowWalk = Taught(TC.Walk, 400, 3.0, 0.9), unsure = D.NewTrack(TC.Car);
            for (int i = 0; i < 60; i++)
                D.RecordOutcome(ref unsure, i % 5 == 0);
            both = new[] { Lodge(4000.0), Depot(700.0, 3000.0) };
            check(Choose(both, Guest(freeCar: true), slowWalk, unsure, start).ToDepot, "LS-7 a car trip that fails 4 times in 5 loses to the depot", "");
            p = Choose(both, Guest(freeCar: true, hoursLeft: 5.0), slowWalk, unsure, start);
            check(!p.ToDepot && p.Class == TC.Car && p.Fits, "LS-7 the depot does not fit: the drive to the nearest road lodge", "");
            both[0].CarFits = false;
            check(!Choose(both, Guest(freeCar: true, hoursLeft: 5.0), slowWalk, unsure, start).Fits, "LS-7 not to a lodge without a space", "");
        }

        /// <summary>The second choice needs an honest trip that fits, and its log flags are those of the new target.</summary>
        private static void SecondChoice(Func<bool, string, string, bool> check)
        {
            D.ClassTrack walk = D.NewTrack(TC.Walk), car = D.NewTrack(TC.Car), start = D.NewTrack(TC.NoCarFar), slowWalk = Taught(TC.Walk, 400, 3.0, 0.9);
            // 5 hours left. The walk to the depot takes 4, the plain start to a lodge 2 km away 2.2, the honest trip 5.7
            Place[] both = { Lodge(2000.0), Depot(700.0, 1500.0) };
            SkiDayPick p = Choose(both, Guest(hoursLeft: 5.0), slowWalk, car, start);
            check(D.ClaimFits(Now, After(5.0), After(5.0), D.TripHours(2000.0, start)) && p.ToDepot && !p.Fits, "LS-7 no second choice that only looks quick enough", $"{p.Target}, {S(p.Hours)}");
            both[1] = Depot(890.0, 1500.0);
            p = Choose(both, Guest(hoursLeft: 5.0), walk, car, Taught(TC.NoCarFar, 400, 0.5, 2.0));
            check(p.ToDepot && !p.Fits, "LS-7 nor with learned plain trips while the line trip is longer", "");
            D.ClassTrack goodLine = Taught(TC.NoCarFar, 400, 0.5, 2.0, true);
            for (int i = 0; i < 900; i++)
                D.RecordOutcome(ref goodLine, false, true);
            both = new[] { Lodge(2000.0, true), Depot(700.0, 1500.0) };
            p = Choose(both, Guest(hoursLeft: 5.0), slowWalk, car, goodLine);
            check(Choose(both, Guest(), slowWalk, car, goodLine).ToDepot && !p.ToDepot && p.Line && p.Fits && !p.LeavesCar && !p.Redirected && !p.PastLodge,
                  "LS-7 an honest trip that fits is taken", S(p.HonestHours));
            // The lots are full and the car stays at home: from the depot to the lodge by line
            p = Choose(new[] { Lodge(2000.0, true, false), Depot(700.0, 1500.0) }, Guest(freeCar: true, lots: false, hoursLeft: 5.0), slowWalk, car, goodLine);
            check(!p.ToDepot && p.Fits && p.LeavesCar && !p.Redirected && !p.PastLodge, "LS-7 swapped to the lodge without the car: the car stays at home", $"{p.Target} {p.LeavesCar} {p.Redirected}");
            // And back: the line wins, but only the drive to the depot fits
            D.ClassTrack line = Taught(TC.NoCarFar, 400, 4.0, 4.0, true), jam = D.NewTrack(TC.Car);
            for (int i = 0; i < 900; i++)
                D.RecordOutcome(ref jam, false);
            Place[] far = { Lodge(2000.0, true, false), Depot(2500.0, 1500.0) };
            check(Choose(far, Guest(freeCar: true, lots: false), walk, jam, line).LeavesCar, "LS-7 (the line wins while there is time)", "");
            p = Choose(far, Guest(freeCar: true, lots: false, hoursLeft: 5.0), walk, jam, line);
            check(p.ToDepot && p.Class == TC.Car && p.Fits && !p.LeavesCar && p.Redirected && !p.PastLodge, "LS-7 swapped to the depot by car: no car left at home, and sent on from a full lot", $"{p.Target} {p.LeavesCar} {p.Redirected}");
            // From the depot to the next lodge with a space, and to one with a space of its own
            p = Choose(new[] { Lodge(3000.0, carFits: false), Lodge(4000.0), Depot(700.0, 1500.0) }, Guest(freeCar: true, hoursLeft: 5.0), slowWalk, jam, start);
            check(p.Target == 1 && p.Redirected && !p.LeavesCar, "LS-7 swapped to the next lodge with a space: sent on", p.Target.ToString());
            p = Choose(new[] { Lodge(3000.0), Lodge(4000.0), Depot(700.0, 1500.0) }, Guest(freeCar: true, hoursLeft: 5.0), slowWalk, jam, start);
            check(p.Target == 0 && !p.Redirected && !p.LeavesCar, "LS-7 swapped to the nearest lodge with a space: not sent on", p.Target.ToString());
        }

        /// <summary>The pass sale rates a home without a car by the trips to a lodge with a line stop when its nearest lodge has one.</summary>
        private static void PassSale(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            for (int i = 0; i < 200; i++)
                D.RecordOutcome(ref t, i % 5 != 0, true);
            double plain = D.Confidence(TC.NoCarFar, t), line = D.LineConfidence(t);
            check(Same(D.SaleConfidence(TC.NoCarFar, false, 0.9, 0.8, plain, line), plain) && plain == 0.1, "LS-11 without a line the sale reads the same number as before", S(plain));
            check(Same(D.SaleConfidence(TC.NoCarFar, true, 0.9, 0.8, plain, line), line) && line > 0.75, "LS-11 with a line that works it reads the trust of those trips", S(line));
            check(D.SaleConfidence(TC.Walk, true, 0.9, 0.8, plain, line) == 0.9 && D.SaleConfidence(TC.Car, true, 0.9, 0.8, plain, line) == 0.8, "LS-11 homes that walk or have a car: no change", "");
        }

        private static void Coach(Func<bool, string, string, bool> check)
        {
            check(Near(D.CoachRideHours(3300.0), 1.3) && Near(D.CoachDayHours(D.CoachRideHours(3300.0)), 3.1), "LS-7 3.3 km: 1.3 h by coach, and 3.1 h with the wait and the ride back", "");
            check(D.CoachRideHours(double.NaN) == 0.0 && D.CoachRideHours(double.PositiveInfinity) == 0.0 && D.CoachDayHours(0.0) == 0.5, "LS-7 an unknown distance counts the wait alone", "");
            // 711 m on foot were measured as 141 minutes on the clock
            check(Near(0.711 / D.StartSpeedWalk, 141.0 / 60.0, 0.05), "LS-7 the start speed on foot is the measured one", S(0.711 / D.StartSpeedWalk));
            check(!D.CoachRidesRun && D.CoachFitHours(3.0) == 0.0, "LS-7 no coach carries guests yet: its hours are not in the day a depot guest needs", "");
        }

        private static void Serves(Func<bool, string, string, bool> check)
        {
            check(D.LineServes(true, true, true, 3, false) && D.LineServes(true, true, true, 1, true), "LS-8 a stop of a running line counts, also with too few vehicles", "");
            check(D.LineServes(true, true, true, 0, false), "LS-8 a line just drawn and a day line at 05:00 have no vehicle yet and count", "");
            check(!D.LineServes(true, true, true, 0, true), "LS-8 a line that finds no vehicle does not", "");
            check(!D.LineServes(true, false, true, 3, false) && !D.LineServes(false, true, true, 3, false) && !D.LineServes(true, true, false, 3, false),
                  "LS-8 nor a line that does not run by day, a stop that is switched off, or a line with a broken path", "");
            check(D.LineStopNear(0.0) && D.LineStopNear(300.0) && !D.LineStopNear(300.1) && !D.LineStopNear(double.NaN), "LS-8 within 300 m, inclusive", "");
        }

        /// <summary>The loop of ParkingPeopleOf over the area's targets: -1 as soon as a lodge that needs a pool has none.</summary>
        private static int Room(int present, params (bool depot, bool mountain, int room)[] targets)
        {
            int room = 0;
            bool any = false;
            foreach ((bool depot, bool mountain, int free) in targets)
            {
                if (!D.ParksGuests(true, mountain, depot))
                    continue;
                if (free < 0)
                    return -1;
                any = true;
                room += free;
            }
            return any ? present + room : -1;
        }

        private static void Parking(Func<bool, string, string, bool> check)
        {
            check(Room(40, (false, false, 60)) == 100 && Room(40, (false, false, 60), (true, false, -1)) == 100, "LS-9 a depot leaves the parking limit of the lodge as it is", "");
            check(Room(40, (false, false, 60), (false, true, -1)) == 100, "LS-9 as a mountain lodge always did", "");
            check(Room(40, (false, false, 60), (false, false, -1)) == -1 && Room(40, (true, false, -1)) == -1, "LS-9 a lodge not counted yet, and no lodge at a road: no limit", "");
            check(!D.ParksGuests(false, false, false), "LS-9 a lodge that takes no guests does not count", "");
        }

        private static int Count(string text, string part) => text.Split(new[] { part }, StringSplitOptions.None).Length - 1;

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string root = Path.GetDirectoryName(typeof(LineStopTests).Assembly.Location) ?? ".";
            while (root != null && !Directory.Exists(Path.Combine(root, "mod", "SkiResortMod", "Systems")))
                root = Path.GetDirectoryName(root);
            string Read(string f) => File.ReadAllText(Path.Combine(root ?? ".", "mod", "SkiResortMod", "Systems", f));
            string days = Read("SkiDaySystem.cs"), jobs = Read("SkiDaySystem.Jobs.cs");
            check(Count(days, "m_LineTrustOn = ") == 1 && days.Contains("private bool m_LineTrustOn = true;") && days.Contains("LineTrustOn = (byte)(m_LineTrustOn ? 1 : 0),"),
                  "LS-10 the switch is on, and no load or option writes it", "");
            check(jobs.Contains("bool HasLine(int li) => LineTrustOn != 0 &&") && jobs.Contains("LineRule = LineTrustOn != 0,"),
                  "LS-10 off: no line stop, no coach hours, and the depot in reach wins", "");
            check(jobs.Contains("if (!SkiDayRules.ParksGuests(LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None, Lodges[li].NoRoadNeeded != 0, Lodges[li].IsDepot != 0))"),
                  "LS-10 the parking term skips a depot, with the switch on or off", "");
            int site = days.IndexOf("h = site.Schedule(h);", StringComparison.Ordinal), stops = days.IndexOf("ScheduleLineStops(ref h, ref all,", StringComparison.Ordinal),
                claim = days.IndexOf("h = claim.Schedule(", StringComparison.Ordinal);
            check(site > 0 && stops > site && claim > stops, "LS-10 the stops are known before the claims of the same pass", $"{site}, {stops}, {claim}");
            check(days.Contains("m_LineDue = true;   // the lodges can stand elsewhere") && days.Contains("if (areas && ++m_LinePasses >= Tuning.LineStopPasses)"),
                  "LS-10 a new snapshot and every 16th pass look again", "");
            check(Count(jobs, "c.Line != 0") == 10 && jobs.Contains("road[ti * 2], TripKnobs, road[ti * 2 + 1]"), "LS-10 every lesson and outcome of a claim knows whether it was a line claim",
                  Count(jobs, "c.Line != 0").ToString());
            check(jobs.Contains("(state.m_Flags & Game.Routes.StopFlags.Active) != 0") && jobs.Contains("info.m_Distance > 0f && info.m_Duration > 0f"), "LS-10 a closed stop and a broken path are read", "");
            check(Count(jobs, ".Pick(new SkiDayGuest") == 1 && Count(jobs, "near.Add(li,") == 1, "LS-10 the claim job asks SkiDayTargets, nothing else picks a target", "");
            string sale = Read("SkiLiftTicketSystem.Presale.cs");
            check(Count(days, "m_PresaleLines.Add(") == Count(days, "targetXz.Add(") && Count(sale, "m_SaleTargetLines.CopyFrom(m_SkiDay.PresaleTargetLines);") == 1 &&
                  sale.Contains("TargetLines = m_SaleTargetLines.AsArray(),") && sale.Contains("SkiDayRules.SaleConfidence(cls, line, "), "LS-11 every target of the sale brings its line stop, a closed lodge too", "");
            check(days.Contains("LineText(mem, m) +"), "LS-10 the day line reports the stops", "");
            check(!Read("SaveLayouts.cs").Contains("Line" + "Trust") && !Read("SaveLayouts.cs").Contains("LineStop"), "LS-10 nothing new in a save", "");
        }
    }
}
