// Headless tests for the guests at a mid station whose cabins run through (SkiRiderSystem.Through.cs). Cases:
// - RB-1 the trade at the seam: both ways, the same seat, the loads, one ride for one boarding. RB-2 a taken seat, a full cabin
// - RB-3 an error never leaves CrossSeam or SeamClosed. RB-4 who stays seated. RB-5 a guest whose seam is gone gets off. RB-6 a long stop
//   behind the seam. RB-7 a seam that closes, and lifts that are being read again
// Run from the repo root: dotnet run --project tests/RideBatch/RideBatch.csproj -c Release
// Prints `FAIL  where: msg` lines and one SUMMARY line. Environment.ExitCode = failures.

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private static int s_Checks, s_Failures;

        private static void Check(bool ok, string where, string msg)
        {
            s_Checks++;
            if (ok)
                return;
            s_Failures++;
            Console.WriteLine("FAIL  ride/" + where + ": " + msg);
        }

        private static Entity E(int i) => new Entity { Index = i, Version = 1 };

        private static readonly Entity s_LowerBase = E(1), s_Top = E(2), s_UpperBase = E(3), s_Summit = E(4), s_LowerCabin = E(10), s_UpperCabin = E(20);

        private static SkiRiderSystem World()
        {
            int gondola = SkiCatalog.LiftById("gondola").Index;
            var w = new SkiRiderSystem();
            w.m_Loops.Add(new RideLoop { Base = s_LowerBase, Top = s_Top, TypeIndex = gondola });
            w.m_Loops.Add(new RideLoop { Base = s_UpperBase, Top = s_Summit, TypeIndex = gondola });
            w.m_VehicleLoop[s_LowerCabin] = 0;
            w.m_VehicleLoop[s_UpperCabin] = 1;
            SkiResortDaySystem.Current = new SkiResortDaySystem();
            SkiSeasonReportSystem.Current = new SkiSeasonReportSystem();
            return w;
        }

        private Rider Seat(int id, bool inUpper, int seat, bool through, bool down)
        {
            var r = new Rider { Body = E(id), Citizen = E(id + 1000), Vehicle = inUpper ? s_UpperCabin : s_LowerCabin, Host = inUpper ? s_UpperBase : s_LowerBase, Through = through, Down = down, BoardedAt = 5 };
            m_Riders[r.Body] = r;
            EntityManager.Seats[r.Body] = new Game.Objects.Relative { m_Position = SeatAt(m_Loops[0], seat) };
            m_Load[r.Vehicle] = LoadOf(r.Vehicle) + 1;
            return r;
        }

        private int SeatNow(Rider r) => SeatOf(m_Loops[0], r, SeatsOf(m_Loops[0]));

        private void Cross() => CrossSeam(s_LowerCabin, s_UpperCabin, s_LowerBase, s_UpperBase);

        private static void Trade()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 3, true, false), stays = w.Seat(101, false, 0, false, false), down = w.Seat(102, true, 5, true, true), off = w.Seat(103, true, 1, false, true);
            w.m_CardBook.Begin(1u, up.Citizen, up.Lodge);
            w.CountRideUp(w.m_Loops[0], up);
            w.CountRideUp(w.m_Loops[0], up);
            w.Cross();
            Check(up.Vehicle == s_UpperCabin && up.Host == s_UpperBase && w.SeatNow(up) == 3 && up.Leg == LegSecond && !up.Through && up.BoardedAt == 1000, "RB-1", "the guest who goes on up did not trade cabins on the same seat");
            Check(down.Vehicle == s_LowerCabin && down.Host == s_LowerBase && w.SeatNow(down) == 5 && down.Down, "RB-1", "the guest who goes on down did not trade cabins on the same seat");
            Check(stays.Vehicle == s_LowerCabin && off.Vehicle == s_UpperCabin, "RB-1", "a guest who gets off went over the seam");
            Check(w.LoadOf(s_LowerCabin) == 2 && w.LoadOf(s_UpperCabin) == 2 && w.m_DownCabins.Contains(s_LowerCabin), "RB-1", "the loads are wrong");
            Check(SkiResortDaySystem.Current.RodeOn == 1 && SkiSeasonReportSystem.Current.RodeOn == 1, "RB-1", "the upper lift did not carry one guest");
            w.CountRideUp(w.m_Loops[1], up);
            w.m_CardBook.TryGet(1u, up.Citizen, out SkierDayBook<Entity>.Entry e);
            Check(e.Rides == 1 && Math.Abs(e.VerticalM - 400f) < 0.01f && w.Observed == 2, "RB-1", $"one boarding counts {e.Rides} rides and {e.VerticalM} m");
            w.Cross();
            Check(up.Vehicle == s_UpperCabin && down.Vehicle == s_LowerCabin, "RB-1", "a guest goes over the seam twice");
        }

        private static void Seats()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 2, true, false), there = w.Seat(200, true, 2, false, true);
            w.Cross();
            Check(up.Vehicle == s_UpperCabin && w.SeatNow(up) == 0 && w.SeatNow(there) == 2, "RB-2", "a taken seat: not the first free one");

            w = World();
            int seats = SeatsOf(w.m_Loops[0]);
            up = w.Seat(100, false, 2, true, false);
            for (int s = 0; s < seats; s++)
                w.Seat(200 + s, true, s, false, true);
            w.Cross();
            Check(up.Vehicle == s_LowerCabin && !up.Through && w.LoadOf(s_UpperCabin) == seats && w.Stops == 0, "RB-2", "a full cabin takes one more, or its guest never gets off");

            w = World();
            for (int s = 0; s < seats; s++)
            {
                w.Seat(100 + s, false, s, true, false);
                w.Seat(200 + s, true, s, true, true);
            }
            w.Cross();
            Check(w.m_Riders.Values.All(r => r.Vehicle == (r.Down ? s_LowerCabin : s_UpperCabin)), "RB-2", "two full cabins do not trade their guests");
            Check(w.m_Riders.Values.GroupBy(r => (r.Vehicle, w.SeatNow(r))).All(g => g.Count() == 1), "RB-2", "two guests on one seat");
        }

        private static void Errors()
        {
            SkiRiderSystem w = World();
            Rider bad = w.Seat(100, false, 0, true, false), good = w.Seat(101, false, 1, true, false);
            w.ThrowsAt.Add(bad.Body);
            w.Cross();
            Check(w.Stops == 0 && w.Out.Count == 1 && good.Vehicle == s_UpperCabin, "RB-3", "one faulty guest stops the others");

            void Safe(string what, Action<SkiRiderSystem> break_, Action<SkiRiderSystem> call)
            {
                SkiRiderSystem x = World();
                x.Seat(100, false, 0, true, false);
                break_(x);
                try
                {
                    call(x);
                    Check(x.Stops == 1, "RB-3", what + ": custody did not stop");
                    call(x);
                    Check(x.Stops == 1, "RB-3", what + ": custody that is off runs again");
                }
                catch (Exception e)
                {
                    Check(false, "RB-3", what + " throws into the lifts: " + e.GetType().Name);
                }
            }
            Safe("a guest that nothing can put out", x => { x.ThrowsAt.Add(E(100)); x.PutsOut = false; }, x => x.Cross());
            Safe("a broken day count", x => SkiResortDaySystem.Current.Throws = true, x => x.Cross());
            Safe("a broken rider table", x => x.m_Riders[E(150)] = null, x => x.Cross());
            Safe("a broken rider table at a seam that closes", x => x.m_Riders[E(150)] = null, x => x.SeamClosed(s_LowerBase, s_UpperBase));
        }

        private static void Stay()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 0, false, false), down = w.Seat(200, true, 0, false, true);
            Check(!w.StayUp(up.Body, s_Top, s_UpperBase) && !w.StayDown(w.m_Loops[1], down), "RB-4", "stays seated without a seam ahead");
            w.m_ChairPin.Ahead.Add(s_LowerCabin);
            w.m_ChairPin.Ahead.Add(s_UpperCabin);
            Check(w.StayUp(up.Body, s_Top, s_UpperBase) && up.Through && w.StayDown(w.m_Loops[1], down) && down.Through, "RB-4", "does not stay seated");
            up.Through = down.Through = false;
            Check(!w.StayUp(down.Body, s_Top, s_UpperBase) && !w.StayDown(w.m_Loops[1], up), "RB-4", "a guest rides on the wrong way");
            Check(!w.StayUp(E(999), s_Top, s_UpperBase), "RB-4", "a stranger stays seated");
            w.Closed.Add(s_UpperBase);
            Check(!w.StayUp(up.Body, s_Top, s_UpperBase) && !up.Through, "RB-4", "rides on with a closed lift");
            w.Closed.Clear();
            w.TakesDown = false;
            Check(!w.StayDown(w.m_Loops[1], down) && !down.Through, "RB-4", "rides on down where no lift takes it");
            w.TakesDown = true;
            down.Day = false;
            Check(!w.StayDown(w.m_Loops[1], down), "RB-4", "a guest without a day rides on down");
            w.m_ChairPin.Part = true;
            Check(!w.StayUp(up.Body, s_Top, s_UpperBase), "RB-4", "stays seated for a seam that is about to close");
            w.m_ChairPin.Part = false;
            up.RideOn = true;
            Check(!w.StayUp(up.Body, s_Top, s_UpperBase), "RB-4", "a guest who is out for a full round changes");
            up.RideOn = false;
            up.State = CustodyState.Line;
            Check(!w.StayUp(up.Body, s_Top, s_UpperBase), "RB-4", "a guest in a line stays seated");
        }

        private static void Missed()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 0, true, false), down = w.Seat(200, true, 0, true, true);
            w.m_ChairPin.Ahead.Add(s_LowerCabin);
            w.m_ChairPin.Part = true;
            w.DropMissedSeams();
            Check(up.Through, "RB-5", "a seam that waits to close lets its guest off too early");
            Check(!down.Through && w.m_ThroughLeft == 1, "RB-5", "a guest without a seam ahead never gets off");
            w.m_ChairPin.Ahead.Clear();
            w.DropMissedSeams();
            w.DropMissedSeams();
            Check(!up.Through && w.m_ThroughLeft == 2, "RB-5", "a guest whose seam is behind it never gets off");
        }

        private static void LongStop()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 0, true, false);
            w.Cross();
            Check(!w.ComesOverSeam(up), "RB-6", "a cabin far behind the seam counts as just over it");
            w.m_ChairPin.JustBehind.Add(s_UpperCabin);
            Check(w.ComesOverSeam(up), "RB-6", "a guest who stood behind the seam gets off at the base and counts twice");
            up.Down = true;
            Check(!w.ComesOverSeam(up), "RB-6", "a guest on the way down stays in at the base");
            Rider own = w.Seat(101, true, 1, false, false);
            Check(!w.ComesOverSeam(own), "RB-6", "a guest who boarded here counts as one from below");
        }

        private static void Closes()
        {
            SkiRiderSystem w = World();
            Rider up = w.Seat(100, false, 0, true, false), down = w.Seat(200, true, 0, true, true), other = w.Seat(300, true, 1, true, true);
            other.Host = E(77);
            w.SeamClosed(s_LowerBase, s_UpperBase);
            Check(!up.Through && !down.Through && other.Through && w.m_ThroughLeft == 2, "RB-7", "a seam that closes keeps its guests, or lets off those of another one");

            w = World();
            up = w.Seat(100, false, 0, true, false);
            w.m_VehicleLoop.Remove(s_UpperCabin);
            w.Cross();
            Check(!up.Through && up.Vehicle == s_LowerCabin && w.Stops == 0, "RB-7", "lifts that are being read again: the guest stays marked");

            w = World();
            up = w.Seat(100, false, 0, true, true);   // on the way down in a cabin that goes up: marked at the other side
            Rider dead = w.Seat(101, false, 1, true, false);
            w.Dead.Add(dead.Body);
            w.Cross();
            Check(!up.Through && up.Vehicle == s_LowerCabin && dead.Vehicle == s_LowerCabin, "RB-7", "a guest of the other direction, or one that is gone, went over the seam");
        }

        public static int Main()
        {
            Trade();
            Seats();
            Errors();
            Stay();
            Missed();
            LongStop();
            Closes();
            Console.WriteLine($"SUMMARY  RideBatch checks={s_Checks} failures={s_Failures}");
            return Environment.ExitCode = s_Failures;
        }
    }
}
