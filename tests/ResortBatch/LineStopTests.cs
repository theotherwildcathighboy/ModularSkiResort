// LineStopTests - tests for tests/ResortBatch: guests without a car and a lodge with a line stop near it (SkiDayRules.LineConfidence,
// LineTripHours, LineServes), the pick between a bus depot and a lodge (PickDepot, WayHours, CoachRideHours, CoachDayHours), and the parking term
// beside a depot (ParksGuests). A `public static class LineStopTests` with `Run(check)`. Program.Main calls it. LS-1..LS-10.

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
            StartTrip(check);
            Learns(check);
            Expected(check);
            Depot(check);
            Coach(check);
            Serves(check);
            Parking(check);
            Sources(check);
        }

        /// <summary>Guests who all need <paramref name="fixedHours"/> and ride at <paramref name="speed"/>, from 1 to 6 km.</summary>
        private static D.ClassTrack Taught(TC c, int guests, double fixedHours, double speed)
        {
            D.ClassTrack t = D.NewTrack(c);
            for (int i = 0; i < guests; i++)
            {
                double m = c == TC.Walk ? 300.0 + 600.0 * (i % 7) / 6.0 : 1000.0 + 5000.0 * (i % 11) / 10.0;
                D.LearnTrip(ref t, m, Now, After(fixedHours + m / 1000.0 * 1.3 / speed));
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
                D.RecordOutcome(ref t, false);
                double c = D.LineConfidence(t);
                falls &= c <= last;
                last = c;
                if (floorAt == 0 && Near(c, 0.1, 1e-12))
                    floorAt = i;
            }
            check(falls && floorAt == 16 && last == 0.1, "LS-2 failed trips bring it back to 0.1, after 16 in a row", $"at {floorAt}, last {S(last)}");
            t = D.NewTrack(TC.NoCarFar);
            for (int i = 0; i < 400; i++)
                D.RecordOutcome(ref t, i % 5 != 0);
            check(Near(D.LineConfidence(t), 0.8, 0.01) && Near(D.Confidence(TC.NoCarFar, t), 0.8, 0.01), "LS-2 after many trips the arrivals decide, not the start",
                  $"{S(D.LineConfidence(t))}, {S(D.Confidence(TC.NoCarFar, t))}");
        }

        /// <summary>The start trip against the trips the mod learned in two cities with working lines (medians at 1.5 and 3 km: 5.9 and 6.9 hours with a
        /// subway, 6.6 and 8.5 in the other city).</summary>
        private static void StartTrip(Func<bool, string, string, bool> check)
        {
            D.ClassTrack t = D.NewTrack(TC.NoCarFar);
            check(Near(D.LineTripHours(1500.0, t), 5.3) && Near(D.LineTripHours(3000.0, t), 6.6) && Near(D.LineTripHours(5000.0, t), 8.3333333333),
                  "LS-3 the start trip with a line: 1.5 km 5.3 h, 3 km 6.6 h, 5 km 8.3 h", $"{S(D.LineTripHours(1500.0, t))}, {S(D.LineTripHours(3000.0, t))}, {S(D.LineTripHours(5000.0, t))}");
            check(D.LineTripHours(1500.0, t) < 5.9 && D.LineTripHours(1500.0, t) > 0.8 * 5.9 && D.LineTripHours(3000.0, t) < 6.9 && D.LineTripHours(3000.0, t) > 0.8 * 6.9,
                  "LS-3 a little under the measured trips of the better city, never far under", "");
            check(double.IsPositiveInfinity(D.LineTripHours(double.NaN, t)) && double.IsPositiveInfinity(D.LineTripHours(-1.0, t)), "LS-3 a bad distance never fits", "");
        }

        private static void Learns(Func<bool, string, string, bool> check)
        {
            foreach ((double part, double speed) in new[] { (1.5, 4.0), (4.8, 2.4), (4.1, 0.46), (0.0, 2.0) })
            {
                D.ClassTrack t = Taught(TC.NoCarFar, 400, part, speed);
                double worst = 0.0;
                for (double m = 1000.0; m <= 6000.0; m += 500.0)
                    worst = Math.Max(worst, Math.Abs(D.LineTripHours(m, t) - (part + m / 1000.0 * 1.3 / speed)));
                check(worst < 0.35, $"LS-4 what the hill has learned takes the place of the start: {S(part)} h, {S(speed)} km an hour", "off by " + S(worst) + " h");
            }
            D.ClassTrack one = Taught(TC.NoCarFar, 1, 9.0, 1.0);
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

        private static bool Picks(double lodgeM, double depotM, double rideM, in D.ClassTrack noCar, bool child = false, bool withCar = false)
        {
            D.ClassTrack walk = D.NewTrack(TC.Walk);
            return D.PickDepot(withCar, child, lodgeM, depotM, 7, D.WayHours(lodgeM, walk, noCar), D.WayHours(depotM, walk, noCar) + D.CoachDayHours(D.CoachRideHours(rideM)));
        }

        private static void Depot(Func<bool, string, string, bool> check)
        {
            D.ClassTrack start = D.NewTrack(TC.NoCarFar), goodLine = Taught(TC.NoCarFar, 400, 1.5, 4.0);
            check(!Picks(6500.0, 600.0, 7000.0, goodLine), "LS-6 a depot near home with a far coach ride loses to a good line", "");
            check(Picks(6500.0, 600.0, 7000.0, start), "LS-6 the same depot wins while the line is not known to be good", "");
            check(Picks(3500.0, 600.0, 3000.0, start) && Picks(6000.0, 300.0, 6000.0, start), "LS-6 a depot near home beats a far lodge", "");
            check(!Picks(1200.0, 4000.0, 4500.0, start), "LS-6 a depot on the far side of town loses to the lodge", "");
            check(!Picks(900.0, 100.0, 500.0, start) && !Picks(3500.0, 600.0, 3000.0, start, withCar: true), "LS-6 a lodge within walking distance and a guest with a car: never this rule", "");
            check(Picks(6500.0, 600.0, 7000.0, goodLine, child: true), "LS-6 a child cannot go to a far lodge: the depot", "");
            check(Picks(7001.0, 600.0, 7000.0, goodLine) && Picks(double.PositiveInfinity, 600.0, 1000.0, goodLine), "LS-6 the lodge out of reach, or none: the depot", "");
            check(!Picks(3500.0, 7001.0, 1000.0, start) && !Picks(3500.0, double.NaN, 1000.0, start), "LS-6 a depot out of reach, or none: the lodge", "");
            check(D.PickDepot(false, false, 3500.0, 600.0, 7, 5.0, 5.0), "LS-6 the same hours: the depot", "");
            // more coach ride never makes the depot better
            bool order = true, was = true;
            for (double ride = 0.0; ride <= 20000.0; ride += 250.0)
            {
                bool now = Picks(5000.0, 600.0, ride, goodLine);
                order &= was || !now;
                was = now;
            }
            check(order && !was, "LS-6 a longer coach ride only ever turns guests to the lodge", "");
        }

        private static void Coach(Func<bool, string, string, bool> check)
        {
            check(Near(D.CoachRideHours(3300.0), 1.3) && Near(D.CoachDayHours(D.CoachRideHours(3300.0)), 3.1), "LS-7 3.3 km: 1.3 h by coach, and 3.1 h with the wait and the ride back", "");
            check(D.CoachRideHours(double.NaN) == 0.0 && D.CoachRideHours(double.PositiveInfinity) == 0.0 && D.CoachDayHours(0.0) == 0.5, "LS-7 an unknown distance counts the wait alone", "");
            // 711 m on foot were measured as 141 minutes on the clock
            check(Near(0.711 / D.StartSpeedWalk, 141.0 / 60.0, 0.05), "LS-7 the start speed on foot is the measured one", S(0.711 / D.StartSpeedWalk));
            uint closing = After(11.5);   // from 05:00 to 16:30
            double walk = D.TripHours(600.0, D.NewTrack(TC.Walk));
            check(D.ClaimFits(Now, closing, closing, walk + D.CoachDayHours(D.CoachRideHours(6000.0))) && !D.ClaimFits(Now, closing, closing, walk + D.CoachDayHours(D.CoachRideHours(9000.0))),
                  "LS-7 a hill 6 km from the depot fits into the day, one 9 km away does not", "");
        }

        private static void Serves(Func<bool, string, string, bool> check)
        {
            check(D.LineServes(true, true, 3, false) && D.LineServes(true, true, 1, true), "LS-8 a stop of a running line counts, also with too few vehicles", "");
            check(D.LineServes(true, true, 0, false), "LS-8 a line just drawn and a day line at 05:00 have no vehicle yet and count", "");
            check(!D.LineServes(true, true, 0, true), "LS-8 a line that finds no vehicle does not", "");
            check(!D.LineServes(true, false, 3, false) && !D.LineServes(false, true, 3, false), "LS-8 nor a line that does not run by day, nor a point it only passes", "");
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
            check(jobs.Contains("bool HasLine(int li) => LineTrustOn != 0 &&") && jobs.Contains("double coach = LineTrustOn != 0 &&") && jobs.Contains("if (LineTrustOn != 0 && lodge >= 0)"),
                  "LS-10 off: no line stop, no coach hours, and the depot in reach wins", "");
            check(jobs.Contains("if (!SkiDayRules.ParksGuests(LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None, Lodges[li].NoRoadNeeded != 0, Lodges[li].IsDepot != 0))"),
                  "LS-10 the parking term skips a depot, with the switch on or off", "");
            int site = days.IndexOf("h = site.Schedule(h);", StringComparison.Ordinal), stops = days.IndexOf("ScheduleLineStops(ref h, ref all,", StringComparison.Ordinal),
                claim = days.IndexOf("h = claim.Schedule(", StringComparison.Ordinal);
            check(site > 0 && stops > site && claim > stops, "LS-10 the stops are known before the claims of the same pass", $"{site}, {stops}, {claim}");
            check(days.Contains("m_LineDue = true;   // the lodges can stand elsewhere") && days.Contains("if (areas && ++m_LinePasses >= Tuning.LineStopPasses)"),
                  "LS-10 a new snapshot and every 16th pass look again", "");
            check(jobs.Contains("bool line = cls == SkiDayRules.TravelClass.NoCarFar && HasLine(li);") && Count(jobs, "c.Line != 0") == 5, "LS-10 only guests without a car, and their claims remember it",
                  Count(jobs, "c.Line != 0").ToString());
            check(days.Contains("LineText(mem, m) +"), "LS-10 the day line reports the stops", "");
            check(!Read("SaveLayouts.cs").Contains("Line" + "Trust") && !Read("SaveLayouts.cs").Contains("LineStop"), "LS-10 nothing new in a save", "");
        }
    }
}
