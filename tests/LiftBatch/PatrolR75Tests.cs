// r75/patrol (r73 game check, nights 1-2: "car kept" callers who walked). Pure rule in mod/SkiResortMod/Systems/PatrolSweepRules.cs
// (CarCounts, CarNearHomeM); the live wiring in SkiPatrolSweepSystem.cs (HasCarFor, CarFor, CarFromHomeM, the [patroller] line).
// - PS75-CAR CarCounts: a parked car near home counts, a moving or missing car and a car parked away do not, a bad distance does not
// - PS75-PLAN the r73 callers: a caller whose car stands away is planned for its walk (PlannedOnFoot, CallerTripHours), not the allowance
// - PS75-SRC both pick paths ask HasCarFor with the home, HasCarFor reads the car's parking and distance, the line names them

using System;
using System.IO;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolR75Tests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            CarUnit();
            Plan();
            Sources();
        }

        // ---------------------------------------------------------------- PS75-CAR
        private static void CarUnit()
        {
            Check(R.CarNearHomeM > 0f && R.CarNearHomeM <= 200f, "PS75-CAR", $"the limit is a car on the home's lot or street ({R.CarNearHomeM} m)");
            Check(R.CarCounts(true, 0f) && R.CarCounts(true, 40f) && R.CarCounts(true, R.CarNearHomeM), "PS75-CAR",
                  "a parked car at the home, 40 m away and at the limit counts");
            Check(!R.CarCounts(true, R.CarNearHomeM + 1f) && !R.CarCounts(true, 1400f), "PS75-CAR",
                  "a parked car past the limit (1,400 m: the r73 walkers' range) does not count");
            Check(!R.CarCounts(false, 10f), "PS75-CAR", "a car that is not parked adds no car methods (TripNeededSystem.cs:1169-1188): it does not count");
            Check(!R.CarCounts(true, float.NaN) && !R.CarCounts(true, -1f) && !R.CarCounts(true, float.PositiveInfinity), "PS75-CAR",
                  "a bad distance does not count");
        }

        // ---------------------------------------------------------------- PS75-PLAN
        /// <summary>r73 night 2 (allowance 1.69 h): three "car kept" callers. Planned at the allowance with a car, all three ran past it
        /// (1,411 m: walk only, Lost after 3.48 h; 1,465 m: walk then car, 4.13 h; 1,247 m: walk then car, 1.89 h). With their car away from
        /// home they are planned for the walk. A car at home keeps the allowance.</summary>
        private static void Plan()
        {
            double allow = 1.69;
            var callers = new (float m, double took)[] { (1411f, 3.48), (1465f, 4.13), (1247f, 1.89) };
            int longer = 0, onFoot = 0;
            foreach (var c in callers)
            {
                bool car = R.CarCounts(true, 900f);   // a car parked far from home (the hypothesis the new line checks)
                double trip = R.CallerTripHours(car, c.m, allow);
                if (trip > allow)
                    longer++;
                if (R.PlannedOnFoot(car, c.m, allow))
                    onFoot++;
            }
            Check(longer == callers.Length && onFoot == callers.Length, "PS75-PLAN",
                  $"r73 night 2: the {callers.Length} callers whose car stood away are planned for their walk ({longer} longer than {allow} h, {onFoot} planned on foot)");
            Check(R.CallerTripHours(R.CarCounts(true, 60f), 1411f, allow) == allow && !R.PlannedOnFoot(R.CarCounts(true, 60f), 1411f, allow),
                  "PS75-PLAN", "the same caller with its car parked 60 m from home keeps the allowance");
            // r73 night 1: the 816 m and 882 m "car kept" callers drove in 0.89-2.09 h on a 6.00 h allowance: with a car near home unchanged
            Check(R.CallerTripHours(R.CarCounts(true, 50f), 816f, 6.0) == 6.0 && R.CallerTripHours(R.CarCounts(true, 50f), 882f, 6.0) == 6.0,
                  "PS75-PLAN", "r73 night 1: the callers who drove keep the allowance");
        }

        // ---------------------------------------------------------------- PS75-SRC
        private static void Sources()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string staff = Body(s, "private void CallStaff(", "private static bool SendDue(");
            string replace = Body(s, "private bool PickReplacement(", "private void RequestReplacement(");
            Check(staff != null && staff.Contains("HasCarFor(c, homeBuilding)") && replace != null && replace.Contains("HasCarFor(c, home)") &&
                  !s.Contains("HasCarFor(c)"), "PS75-SRC", "the roster and the replacement ask HasCarFor with the caller's home");
            string has = Body(s, "private bool HasCarFor(", "private Entity CarFor(");
            Check(has != null && has.Contains("PatrolSweepRules.CarCounts(") && has.Contains("Game.Vehicles.ParkedCar") && has.Contains("CarFromHomeM(car, home)"),
                  "PS75-SRC", "HasCarFor counts the car its trip would use only when parked near home");
            string carFor = Body(s, "private Entity CarFor(", "private float CarFromHomeM(");
            Check(carFor != null && carFor.Contains("KeepsCar(citizen)") && carFor.Contains("car.m_Keeper == Entity.Null") &&
                  carFor.Contains("CitizenAge.Child") && carFor.Contains("PersonalCarFlags.HomeTarget"), "PS75-SRC",
                  "CarFor: the kept car first, else vanilla's reservation order (GetFreeCar, child, bicycle away)");
            string text = Body(s, "private static string CarText(", "private static string TripText(");
            Check(text != null && text.Contains("p.CarM") && text.Contains("p.CarParked") && text.Contains("PatrolSweepRules.CarNearHomeM"),
                  "PS75-SRC", "the [patroller] line names where the car stood at the send and the limit");
        }

        private static string Body(string s, string start, string end)
        {
            int a = s.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = s.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? null : s.Substring(a, b - a);
        }
    }
}
