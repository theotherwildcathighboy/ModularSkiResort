// The Ski Bus Station's rules: the bays, the role of a station, the walk to the lodge in the plan, and who sets out for a bus.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Board = SkiResortMod.Systems.SkiBusBoard;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Station = SkiResortMod.Systems.SkiBusStationPlan;

namespace ResortBatch
{
    public static class SkiBusStationTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            const string w = "bus station";
            const float busM = 12.32f, busWide = 2.55f, half = 20f;
            bool apart = Station.Bays.Length == SkiBusFleetRules.MaxBuses, inside = true;
            for (int i = 0; i < Station.Bays.Length; i++)
            {
                Station.Bay b = Station.Bays[i];
                double turn = b.Heading * Math.PI / 180.0, halfX = Math.Abs(Math.Sin(turn)) * busM / 2 + Math.Abs(Math.Cos(turn)) * busWide / 2,
                       halfZ = Math.Abs(Math.Cos(turn)) * busM / 2 + Math.Abs(Math.Sin(turn)) * busWide / 2;
                inside &= Math.Abs(b.X) + halfX < half && Math.Abs(b.Z) + halfZ < half;
                for (int k = 0; k < i; k++)
                    apart &= Station.Bays[k].Heading == b.Heading && Math.Abs(Station.Bays[k].Z - b.Z) >= busWide + 2.0 && Station.Bays[k].Z > b.Z;
            }
            check(apart && inside, w, "a bay for each bus a stop can own, on the lot, side by side, number 1 next to the street");
            check(Station.IsDropOff(true, 0f) && Station.IsDropOff(true, 200f) && !Station.IsDropOff(true, 200.5f) && !Station.IsDropOff(false, 10f) && !Station.IsDropOff(true, float.PositiveInfinity) &&
                  !Station.IsDropOff(true, float.NaN), w, "the drop-off: within 200 m of a hill lodge");
            check(Station.PlaceAt(0, 4, false) == 0 && Station.PlaceAt(3, 4, false) == 3 && Station.PlaceAt(0, 4, true) == 3 && Station.PlaceAt(3, 4, true) == 0, w, "bay 1 first in town, bay 4 first at the hill");
            check(Station.Billed(1, false, false) == 1 && Station.Billed(3, false, false) == 3 && Station.Billed(1, true, false) == 0 && Station.Billed(3, true, false) == 2 && Station.Billed(3, true, true) == 0, w,
                  "a stop pays for each bus, a station for each after the first, a drop-off for none");
            check(Station.Boards(false, 9.0, 5, 3) && Station.Boards(true, 9.0, 0, 3) && Station.Boards(true, 9.0, 5, 0) && Station.Boards(true, 0.1, 5, 3) && !Station.Boards(true, 0.25, 5, 3), w,
                  "a bus that leaves the last skiers behind waits only for those on the way. The last bus waits for all");

            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
            Plan.Offer near = Plan.OfferOf(day, t, 6.0, Plan.At.Stop, 2.0, 0.0, 0.0, 30), far = near;
            far.Walk = Plan.WalkHours(150.0);
            check(near.Walk == 0.0 && far.Walk > 0.4 && far.Walk < 0.8, w, "150 m on foot cost over half an hour on the clock");
            check(Math.Abs(Plan.Arrives(far, 6.0, 0.2) - Plan.Arrives(near, 6.0, 0.2) - far.Walk) < 1e-9 && Math.Abs(Plan.SkiUntil(near, 0.2, 18.0) - Plan.SkiUntil(far, 0.2, 18.0) - far.Walk) < 1e-9, w,
                  "the walk is part of the plan, both ways");
            int later = 0, lost = 0;
            for (double walk = 0.0; walk < 1.5; walk += 0.1)
                for (double homeBy = 14.0; homeBy < 25.0; homeBy += 0.1)
                {
                    BusAnswer a = Plan.Judge(near, 6.0, walk, homeBy, 16.5), b = Plan.Judge(far, 6.0, walk, homeBy, 16.5);
                    later += a != BusAnswer.Planned && b == BusAnswer.Planned ? 1 : 0;
                    lost += a == BusAnswer.Planned && b != BusAnswer.Planned ? 1 : 0;
                }
            check(later == 0 && lost > 0, w, "nobody gets a plan because of the walk, and who has too little time gets none");
            WholeEvenings(check);
            LongWaits(check);
            Crowds(check);
            Lanes(check);
            WaysIn(check);
            Ends(check);
            StepsOff(check);
            WaysOn(check);
            Ground(check);
        }

        /// <summary>The ground object lies on the station and is no obstacle. Without the file (before its import) there is nothing to check.</summary>
        private static void Ground(Func<bool, string, string, bool> check)
        {
            const string w = "bus station ground", name = SkiCatalog.Names.BusStation + "Ground";   // RoofSnowRules.PlowedPrefab
            string file = Path.Combine("gamedata-mirror", "ImportedData", name, name + ".Prefab");
            if (!File.Exists(file))
                return;
            string ground = File.ReadAllText(file), station = File.ReadAllText(Path.Combine("gamedata-mirror", "ImportedData", SkiCatalog.Names.BusStation, SkiCatalog.Names.BusStation + ".Prefab"));
            Match id = Regex.Match(File.ReadAllText(file + ".cid"), "[0-9a-f]{32}");
            check(id.Success && Regex.Matches(station, "\"m_Object\": \\$fstrref:\"CID:" + id.Value).Count == 1, w, "the station has one row with its ground");
            Match volume = Regex.Match(ground, "Game\\.Prefabs\\.CollisionVolume, Game\".*?\"m_OccupyZone\"", RegexOptions.Singleline);
            check(volume.Success, w, "it has a CollisionVolume, else the game hides it at a road and people walk around it");
            check(Regex.Matches(volume.Value, "\"m_(Pedestrian|Vehicle)Avoidance\": false").Count == 2 && volume.Value.Contains("\"m_Circular\": false"), w, "nobody walks or drives around the ground");
            Match size = Regex.Match(volume.Value, "\"x\": ([0-9.]+).*?\"z\": ([0-9.]+)", RegexOptions.Singleline);
            check(size.Success && double.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) <= 39.0 && double.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture) <= 39.0, w,
                  "its volume ends 0.5 m inside the lot, so no road at the edge hides it");
        }

        /// <summary>
        /// People get from the street to every place where they wait. An access mark joins the two nearest of: the street, a piece of the walk (not two that touch)
        /// and an area (WaypointConnectionSystem.FindLane, 1.7.0f1: 10 m at most, and only what is nearer than the street, from a mark that starts on the lot).
        /// </summary>
        private static void WaysIn(Func<bool, string, string, bool> check)
        {
            const string w = "bus station ways in";
            string plan = File.ReadAllText(Path.Combine("assets", "blender", "ski_bus_station.data.json"));
            const double half = 20.0, walkHalf = 1.0;
            List<double[]> walk = Points(plan, "walk"), marks = Points(plan, "access");
            List<List<double[]>> stands = Stands(plan);
            int pieces = walk.Count - 1, places = 1 + pieces + stands.Count;
            var root = new int[places];   // 0 the street, then the pieces of the walk, then the areas
            for (int i = 0; i < places; i++)
                root[i] = i > 1 && i <= pieces ? 1 : i;
            foreach (double[] m in marks)
            {
                var near = new List<KeyValuePair<double, int>> { new KeyValuePair<double, int>(half - m[1], 0) };
                double best = double.PositiveInfinity;
                int piece = 0;
                for (int i = 0; i < pieces; i++)
                {
                    double d = Math.Max(0.0, ToLine(m, walk[i], walk[i + 1]) - walkHalf);
                    if (d < best)
                        (best, piece) = (d, 1 + i);
                }
                near.Add(new KeyValuePair<double, int>(best, piece));
                for (int i = 0; i < stands.Count; i++)
                    near.Add(new KeyValuePair<double, int>(ToArea(m, stands[i]), 1 + pieces + i));
                near.Sort((a, b) => a.Key.CompareTo(b.Key));
                if (near[1].Key > 10.0 || near[0].Value != 0 && near[1].Key > half - m[1])
                    continue;
                int from = root[near[0].Value], to = root[near[1].Value];
                for (int i = 0; i < places; i++)
                    if (root[i] == from)
                        root[i] = to;
            }
            check(stands.Count == Station.Bays.Length, w, $"{stands.Count} areas to wait in: the plaza at bay 1 and an island for each other bay");
            for (int i = 0; i < stands.Count; i++)
                check(root[1 + pieces + i] == root[0], w, $"people get from the street to area {i + 1}");
            check(root[1] == root[0], w, "the walk begins at the street");
            check(!plan.Contains("\"spawn\""), w, "no walk-in spots: there the game takes a guest into the building before the bus code sees him");
        }

        /// <summary>
        /// Where people stand at the end of their walk. The game's own choice (PathfindTargetSeeker.FindTargets, CitizenUtils.GetPathfindWeights, 1.7.0f1): each area
        /// costs a random 0 to 30, three of the four 30 more, and each second on foot 1.25 to 10. So most people go to the nearest area. The bus code
        /// leads a guest whose bus is in another bay to the area at WaitAt. In the area he stands anywhere.
        /// </summary>
        private static void Ends(Func<bool, string, string, bool> check)
        {
            const string w = "bus station end points";
            const int People = 10000;
            const double WalkMps = 1.67;   // SkiLiftDayRules.WalkMps
            string plan = File.ReadAllText(Path.Combine("assets", "blender", "ski_bus_station.data.json"));
            List<List<double[]>> stands = Stands(plan);
            var random = new Random(471);
            double Next(double to) => random.NextDouble() * to;
            foreach (double from in new[] { -20.0, 20.0 })
            {
                int plaza = 0;
                for (int i = 0; i < People; i++)
                {
                    int pick = random.Next(stands.Count), best = -1;
                    double cost = double.PositiveInfinity, second = 10.0 - 8.75 * random.Next(16) / 15.0;
                    for (int a = 0; a < stands.Count; a++)
                    {
                        double depth = double.NegativeInfinity;
                        foreach (double[] p in stands[a])
                            depth = Math.Max(depth, p[1]);
                        double walk = Next(8.0) + (a == 0 ? Math.Abs(from + 1.6) + 20.0 - depth : Math.Abs(from + 9.6) + 20.0 - depth + 2.6);
                        double its = (a == pick ? 0.0 : 30.0) + Next(30.0) + second * walk / WalkMps;
                        if (its < cost)
                            (cost, best) = (its, a);
                    }
                    plaza += best == 0 ? 1 : 0;
                }
                check(plaza >= People * 7 / 10, w, $"the game's own choice, from x {from:F0}: {plaza} of {People} at the plaza");
                for (int bay = 0; bay < Station.Bays.Length; bay++)
                {
                    Station.WaitAt(bay, out float x, out float z);
                    int area = stands.FindIndex(s => Inside(s, x, z)), others = stands.FindAll(s => Inside(s, x, z)).Count;
                    if (!check(area == bay && others == 1, w, $"bay {bay + 1} has area {area + 1} for its people, expected {bay + 1}, in {others} area(s)"))
                        continue;
                    int near = 0, street = 0;
                    for (int i = 0; i < People; i++)
                    {
                        double px, pz;
                        do
                            (px, pz) = (Next(40.0) - 20.0, Next(40.0) - 20.0);
                        while (!Inside(stands[area], px, pz));
                        double toBus = pz - Station.Bays[bay].Z - 1.25;
                        near += toBus > 0.0 && toBus < (bay == 0 ? 7.0 : 3.5) ? 1 : 0;
                        street += pz > 15.6 ? 1 : 0;   // in front of the shelter
                    }
                    check(near >= People * 85 / 100 && street <= People * 15 / 100, w, $"bay {bay + 1}, from x {from:F0}: {near} of {People} stand beside their bus, {street} in front of the shelter");
                }
            }
        }

        /// <summary>The way on from the street to a bay, against the walk and the areas of the model.</summary>
        private static void WaysOn(Func<bool, string, string, bool> check)
        {
            const string w = "bus station way on";
            List<double[]> walk = Points(File.ReadAllText(Path.Combine("assets", "blender", "ski_bus_station.data.json")), "walk");
            for (int bay = 1; bay < Station.Bays.Length; bay++)
            {
                Station.WaitAt(bay, out float x, out float z);
                double way = 20.0 - z + x - walk[0][0], on = Station.OnM(bay);
                check(Math.Abs(20.0 + on - way) < 0.01 && on > Station.OnM(bay - 1), w, $"bay {bay + 1}: {way:F1} m from the street by the walk, {on:F1} m more than to the middle");
                float gateX = (float)walk[0][0];
                double gate = 20.1 * 20.1 + gateX * gateX;
                check(Station.OnM(gateX, 20.1f, bay) == on && Station.OnM(0f, 60f, bay) == on && Math.Sqrt(x * x + z * z) + Station.OnM(x, z, bay) < 0.01 &&
                      Math.Sqrt(gate) + Station.OnM(gateX, 19.9f, bay) < Math.Sqrt(gate) + on, w, $"bay {bay + 1}: in front of the lot the whole way counts, on the lot the rest, on the platform nothing");
            }
            check(Station.OnM(0) == 0f && Station.OnM(0f, 0f, 0) == 0f, w, "bay 1 and a stop without bays: no more than to the middle");
            double near = Plan.WalkHours(60.0 + Station.OnM(3));   // SkiLiftDayRules.InterceptRadiusM
            check(Math.Abs(near - Rides.LastStand) < 0.02 && Math.Abs(Plan.ComesIn(60.0, 0.1, Station.OnM(3)) - near + 0.1) < 1e-6 && double.IsInfinity(Plan.ComesIn(501.0, 0.0, -20.0)) &&
                  !double.IsInfinity(Plan.ComesIn(490.0, 0.0, 20.0)), w, $"nearly there: 60 m from the station and on to the farthest bay are {near * 60.0:F0} minutes");
        }

        /// <summary>Who gets off stands in the area of his bay, clear of the bus lane, the shelter, the things on the platform and the others.</summary>
        private static void StepsOff(Func<bool, string, string, bool> check)
        {
            const string w = "bus station getting off";
            const double Body = 0.3, BusHalf = 1.275;
            string plan = File.ReadAllText(Path.Combine("assets", "blender", "ski_bus_station.data.json")), model = File.ReadAllText(Path.Combine("assets", "blender", "ski_bus_station.py"));
            List<List<double[]>> stands = Stands(plan);
            var things = new List<double[]>();
            foreach (Match thing in Regex.Matches(plan, "\"at\": \\[\\s*(-?[0-9.]+),\\s*0\\.15,\\s*(-?[0-9.]+)\\s*\\]"))
                things.Add(new[] { double.Parse(thing.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(thing.Groups[2].Value, CultureInfo.InvariantCulture) });
            check(things.Count >= 16, w, $"{things.Count} benches, bins, racks and lamps are read from the model's data");
            Match hall = Regex.Match(model, @"xs, xp = xd\([0-9.]+\), xd\(([0-9.]+)\)"), shed = Regex.Match(model, @"x = xd\(c - ([0-9.]+)\)"), curb = Regex.Match(model, @"CURB_OFF = 2\.55 / 2 \+ ([0-9.]+)");
            if (!check(hall.Success && shed.Success && curb.Success, w, "the lines of the shelter walls are read from the model"))
                return;
            double hallZ = 20.0 - double.Parse(hall.Groups[1].Value, CultureInfo.InvariantCulture), curbM = BusHalf + double.Parse(curb.Groups[1].Value, CultureInfo.InvariantCulture),
                   shedM = double.Parse(shed.Groups[1].Value, CultureInfo.InvariantCulture);
            for (int bay = 0; bay < Station.Bays.Length; bay++)
            {
                double wall = bay == 0 ? hallZ : Station.Bays[bay].Z + curbM + shedM, near = double.PositiveInfinity, edge = near, toThing = near, next = near;
                int wrong = 0;
                var at = new List<double[]>();
                for (int n = 0; n < Station.StepOffPlaces; n++)
                {
                    Station.StepOff(bay, n, out float x, out float z);
                    double[] p = { x, z };
                    wrong += stands.FindIndex(s => Inside(s, x, z)) != bay || stands.FindAll(s => Inside(s, x, z)).Count != 1 ? 1 : 0;
                    wrong += z - Body < Station.Bays[bay].Z + curbM || z + Body > wall - 0.13 ? 1 : 0;
                    for (int i = 0, k = stands[bay].Count - 1; i < stands[bay].Count; k = i++)
                        edge = Math.Min(edge, ToLine(p, stands[bay][k], stands[bay][i]));
                    foreach (double[] t in things)
                        toThing = Math.Min(toThing, Math.Sqrt((t[0] - x) * (t[0] - x) + (t[1] - z) * (t[1] - z)));
                    foreach (double[] o in at)
                        near = Math.Min(near, Math.Sqrt((o[0] - x) * (o[0] - x) + (o[1] - z) * (o[1] - z)));
                    if (at.Count > 0)
                        next = Math.Min(next, Math.Sqrt((at[n - 1][0] - x) * (at[n - 1][0] - x) + (at[n - 1][1] - z) * (at[n - 1][1] - z)));
                    at.Add(p);
                }
                check(wrong == 0 && edge >= 0.2, w, $"bay {bay + 1}: {wrong} places outside the area, over the curb or in the shelter, the nearest to an edge {edge:F2} m");
                check(toThing >= 0.65, w, $"bay {bay + 1}: a place {toThing:F2} m from the middle of a bench, a bin or a lamp");
                check(near >= 0.55 && next >= 1.0, w, $"bay {bay + 1}: two places {near:F2} m apart, two in a row {next:F2} m");
            }
            Station.StepOff(1, 3, out float ax, out float az);
            Station.StepOff(1, 3 + Station.StepOffPlaces, out float bx, out float bz);
            Station.StepOff(1, 3 - Station.StepOffPlaces, out float cx, out float cz);
            check(ax == bx && az == bz && ax == cx && az == cz, w, "after the last place the first one again");
        }

        private static bool Inside(List<double[]> ring, double x, double z)
        {
            bool inside = false;
            for (int i = 0, k = ring.Count - 1; i < ring.Count; k = i++)
                inside ^= Station.Crosses((float)x, (float)z, (float)ring[k][0], (float)ring[k][1], (float)ring[i][0], (float)ring[i][1]);
            return inside;
        }

        private static List<List<double[]>> Stands(string plan)
        {
            var stands = new List<List<double[]>>();
            Match all = Regex.Match(plan, "\"stand\": \\[(.*?)\\n \\]", RegexOptions.Singleline);
            foreach (string line in all.Groups[1].Value.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                stands.Add(Triples(line));
            return stands;
        }

        private static List<double[]> Points(string plan, string name) => Triples(Regex.Match(plan, "\"" + name + "\": \\[(.*?)\\n \\]", RegexOptions.Singleline).Groups[1].Value);

        /// <summary>x and z of each [x, y, z].</summary>
        private static List<double[]> Triples(string text)
        {
            var points = new List<double[]>();
            foreach (Match p in Regex.Matches(text, "\\[(-?[0-9.]+), -?[0-9.]+, (-?[0-9.]+)\\]"))
                points.Add(new[] { double.Parse(p.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(p.Groups[2].Value, CultureInfo.InvariantCulture) });
            return points;
        }

        private static double ToLine(double[] p, double[] a, double[] b)
        {
            double dx = b[0] - a[0], dz = b[1] - a[1], t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dz) / Math.Max(1e-9, dx * dx + dz * dz);
            t = Math.Max(0.0, Math.Min(1.0, t));
            return Math.Sqrt((a[0] + t * dx - p[0]) * (a[0] + t * dx - p[0]) + (a[1] + t * dz - p[1]) * (a[1] + t * dz - p[1]));
        }

        private static double ToArea(double[] p, List<double[]> ring)
        {
            double best = double.PositiveInfinity;
            for (int i = 0, k = ring.Count - 1; i < ring.Count; k = i++)
                best = Math.Min(best, ToLine(p, ring[k], ring[i]));
            return Inside(ring, p[0], p[1]) ? 0.0 : best;
        }

        /// <summary>The prefab has a lane through each bay of the table.</summary>
        private static void Lanes(Func<bool, string, string, bool> check)
        {
            const string w = "bus station lanes";
            string file = Path.Combine("gamedata-mirror", "ImportedData", SkiCatalog.Names.BusStation, SkiCatalog.Names.BusStation + ".Prefab");
            if (!check(File.Exists(file), w, $"{file} is not there"))
                return;
            List<double[]> curves = Curves(File.ReadAllText(file));
            for (int b = 0; b < Station.Bays.Length; b++)
            {
                Station.Bay bay = Station.Bays[b];
                double turn = bay.Heading * Math.PI / 180.0, best = double.PositiveInfinity;
                foreach (double[] c in curves)
                    for (int i = 0; i <= 200; i++)
                    {
                        double t = i / 200.0, u = 1.0 - t;
                        double x = u * u * u * c[0] + 3 * u * u * t * c[2] + 3 * u * t * t * c[4] + t * t * t * c[6], z = u * u * u * c[1] + 3 * u * u * t * c[3] + 3 * u * t * t * c[5] + t * t * t * c[7];
                        double dx = u * u * (c[2] - c[0]) + 2 * u * t * (c[4] - c[2]) + t * t * (c[6] - c[4]), dz = u * u * (c[3] - c[1]) + 2 * u * t * (c[5] - c[3]) + t * t * (c[7] - c[5]);
                        if ((dx * Math.Sin(turn) + dz * Math.Cos(turn)) / Math.Max(1e-9, Math.Sqrt(dx * dx + dz * dz)) >= Math.Cos(Station.LaneTurn * Math.PI / 180.0))
                            best = Math.Min(best, Math.Sqrt((x - bay.X) * (x - bay.X) + (z - bay.Z) * (z - bay.Z)));
                    }
                check(best <= Station.LaneM, w, $"bay {b + 1}: the nearest lane in its direction is {best:F2} m away, of {curves.Count} pieces");
            }
        }

        /// <summary>The pieces of the prefab's sub-nets, from above: x and z of a, b, c and d.</summary>
        private static List<double[]> Curves(string prefab)
        {
            var curves = new List<double[]>();
            foreach (Match net in Regex.Matches(prefab, "\"m_NetPrefab\".*?\"m_NodeIndex\"", RegexOptions.Singleline))
            {
                var c = new List<double>();
                foreach (Match at in Regex.Matches(net.Value, "\"([xz])\": (-?[0-9.]+)"))
                    c.Add(double.Parse(at.Groups[2].Value, CultureInfo.InvariantCulture));
                if (c.Count == 8)
                    curves.Add(c.ToArray());
            }
            return curves;
        }

        /// <summary>A bus at the drop-off and its guests, minute by minute: everybody gets on, and the bus never waits for good.</summary>
        private static void WholeEvenings(Func<bool, string, string, bool> check)
        {
            const string w = "bus station";
            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
            int left = 0, tooFull = 0, late = 0, evenings = 0;
            for (int seed = 0; seed < 400; seed++)
            {
                var random = new Random(seed);
                int people = 1 + random.Next(160);
                double walk = Plan.WalkHours(20.0 + 180.0 * random.NextDouble());
                double[] ready = new double[people], there = new double[people];
                for (int i = 0; i < people; i++)
                {
                    ready[i] = 11.0 + 6.0 * random.NextDouble();
                    there[i] = double.PositiveInfinity;
                }
                bool[] gone = new bool[people], aboard = new bool[people];
                double at = 10.0, away = 0.0, hour = 10.0;
                evenings++;
                for (; hour < 40.0 && Array.Exists(gone, g => !g); hour += 1.0 / 60.0)
                {
                    if (hour < away)
                        continue;
                    if (away > 0.0)
                    {
                        at = hour;
                        away = 0.0;
                    }
                    int skiing = 0, lodge = 0, coming = 0, on = 0;
                    double longest = 0.0;
                    for (int i = 0; i < people; i++)
                    {
                        if (gone[i])
                            continue;
                        if (!aboard[i] && there[i] <= hour && Count(aboard, gone) < 80)
                            aboard[i] = true;
                        skiing += ready[i] > hour ? 1 : 0;
                        on += aboard[i] ? 1 : 0;
                        coming += !aboard[i] && !double.IsInfinity(there[i]) ? 1 : 0;
                        lodge += ready[i] <= hour && double.IsInfinity(there[i]) ? 1 : 0;
                        longest = Math.Max(longest, hour - ready[i]);
                    }
                    var home = new Rides.Home { Ready = lodge + coming + on, Waiting = lodge + coming, Skiing = skiing, Seats = 80, Longest = longest };
                    double clock = hour % 24.0;
                    bool boards = Station.Boards(day, t, clock, hour - at, on + coming, home);
                    for (int i = 0; i < people && boards && on + coming < 80; i++)
                        if (!gone[i] && ready[i] <= hour && double.IsInfinity(there[i]))
                        {
                            there[i] = hour + walk;
                            coming++;
                            lodge--;
                        }
                    home.Waiting = boards ? lodge + coming : coming;
                    home.Ready = home.Waiting + on;
                    if (Rides.AtHill(day, t, clock, hour - at, true, false, home) != Rides.Order.Go || on == 0)
                        continue;
                    tooFull += on > 80 ? 1 : 0;
                    late += longest > Rides.MostHomeWait ? 1 : 0;
                    for (int i = 0; i < people; i++)
                        if (aboard[i] && !gone[i])
                            gone[i] = true;
                    away = hour + 2.0 * Rides.MinRide + 0.5;
                }
                left += Array.Exists(gone, g => !g) ? 1 : 0;
            }
            check(left == 0 && tooFull == 0 && late * 50 <= evenings, w, $"{evenings} evenings with a walk to the bus: {left} with somebody left up, {tooFull} buses too full, {late} rides after a wait of more than {Rides.MostHomeWait:F0} hours");
        }

        /// <summary>What became of the guests who wait at the hill for a long time.</summary>
        private struct Waited
        {
            public int SentAway;        // home by the ways of the city
            public double LongestSent;
            public List<double> Left;   // the hours at which the bus left, and with how many
            public List<int> Took;
        }

        /// <summary>One bus at the drop-off, minute by minute, with the rules of the game. <paramref name="ready"/>: the hour at which each guest is ready.
        /// <paramref name="comes"/>: the hours at which the bus arrives. <paramref name="gone"/>: it is removed. <paramref name="broken"/>: it cannot drive any more.</summary>
        private static Waited LongWaits(double[] ready, double walk, double[] comes, double gone = double.PositiveInfinity, double broken = double.PositiveInfinity)
        {
            Rides.RideTimes t = Rides.FromRoad(365.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 22.0, t, true);
            var result = new Waited { Left = new List<double>(), Took = new List<int>() };
            int people = ready.Length;
            var there = new double[people];
            bool[] done = new bool[people], aboard = new bool[people];
            for (int i = 0; i < people; i++)
                there[i] = double.PositiveInfinity;
            for (double hour = 5.0; hour < 34.0 && Array.Exists(done, d => !d); hour += 1.0 / 60.0)
            {
                bool here = result.Left.Count < comes.Length && hour >= comes[result.Left.Count] && hour < gone, drives = here && hour < broken;
                int skiing = 0, lodge = 0, coming = 0, on = 0;
                double longest = 0.0;
                for (int i = 0; i < people; i++)
                {
                    if (done[i])
                        continue;
                    if (ready[i] > hour)
                    {
                        skiing++;
                        continue;
                    }
                    if (!here)
                    {
                        there[i] = double.PositiveInfinity;   // it is gone: he is back at the lodge
                        aboard[i] = false;
                    }
                    aboard[i] |= there[i] <= hour;
                    bool walks = !aboard[i] && !double.IsInfinity(there[i]);
                    if (Rides.EndsWait(hour - ready[i], aboard[i] || walks, drives))
                    {
                        done[i] = true;
                        result.SentAway++;
                        result.LongestSent = Math.Max(result.LongestSent, hour - ready[i]);
                        continue;
                    }
                    on += aboard[i] ? 1 : 0;
                    coming += walks ? 1 : 0;
                    lodge += aboard[i] || walks ? 0 : 1;
                    longest = Math.Max(longest, hour - ready[i]);
                }
                if (!drives)
                    continue;
                double stood = hour - comes[result.Left.Count];
                var home = new Rides.Home { Ready = lodge + coming + on, Waiting = lodge + coming, Skiing = skiing, Seats = 80, Longest = longest };
                bool boards = Station.Boards(day, t, hour % 24.0, stood, on + coming, home);
                for (int i = 0; i < people && boards && on + coming < 80; i++)
                    if (!done[i] && !aboard[i] && ready[i] <= hour && double.IsInfinity(there[i]))
                    {
                        there[i] = hour + walk;
                        coming++;
                        lodge--;
                    }
                home.Waiting = boards ? lodge + coming : coming;
                home.Ready = home.Waiting + on;
                if (Rides.AtHill(day, t, hour % 24.0, stood, true, false, home) != Rides.Order.Go || on == 0)
                    continue;
                for (int i = 0; i < people; i++)
                    done[i] |= aboard[i];
                result.Left.Add(hour);
                result.Took.Add(on);
            }
            return result;
        }

        private static double[] Ready(params (int people, double hour)[] groups)
        {
            var ready = new List<double>();
            foreach ((int people, double hour) in groups)
                for (int i = 0; i < people; i++)
                    ready.Add(hour);
            return ready.ToArray();
        }

        /// <summary>The wait of 8 hours at the hill ends while a bus stands there.</summary>
        private static void LongWaits(Func<bool, string, string, bool> check)
        {
            const string w = "bus long waits";
            const double Walk = 1.0 / 3.0;
            string Text(Waited r) => $"{r.SentAway} sent away after at most {r.LongestSent:F2} h, the bus left at {string.Join(" and ", r.Left.ConvertAll(Rides.Clock))} with {string.Join(" and ", r.Took)}";

            Waited r1 = LongWaits(Ready((57, 5.88), (3, 8.2), (18, 19.0)), Walk, new[] { 13.67, 21.0 });
            check(r1.SentAway == 0 && r1.Took.Count == 2 && r1.Took[0] == 60 && r1.Took[1] == 18 && Math.Abs(r1.Left[0] - 5.88 - Rides.MostHomeWait - Rides.LastHomeHold) < 0.05, w,
                "the bus comes after 7:47 hours, and the walk to it takes 20 minutes: it leaves with all 60: " + Text(r1));
            Waited r2 = LongWaits(Ready((10, 10.0), (5, 20.0)), Walk, new[] { 10.5, 21.0 });
            check(r2.SentAway == 0 && r2.Took.Count == 2 && r2.Took[0] == 10 && r2.Took[1] == 5 && Math.Abs(r2.Left[0] - 18.0 - Rides.LastHomeHold) < 0.05, w, "guests in their seats: the bus leaves after 8 hours and a half, and nobody has to get off: " + Text(r2));
            Waited r3 = LongWaits(Ready((57, 5.88), (2, 7.0)), Walk, new[] { 13.67 }, gone: 13.8);
            check(r3.SentAway == 59 && r3.Took.Count == 0 && r3.LongestSent < Rides.MostHomeWait + 0.05, w, "the bus goes away while they walk: after 8 hours they go their own way: " + Text(r3));
            Waited r4 = LongWaits(Ready((10, 10.0), (1, 30.0)), Walk, new[] { 10.5 }, broken: 12.0);
            check(r4.SentAway == 10 && r4.Took.Count == 0 && r4.LongestSent < Rides.MostHomeWait + 0.05, w, "the bus cannot drive any more: its guests do not wait longer than 8 hours: " + Text(r4));
            Waited r5 = LongWaits(Ready((10, 10.0), (1, 17.9), (3, 18.1), (5, 20.0)), Walk, new[] { 10.5, 21.0 });
            check(r5.SentAway == 0 && r5.Took.Count == 2 && r5.Took[0] == 14 && r5.Took[1] == 5 && r5.Left[0] < 18.1 + Walk + 0.1, w, "it waits for those on their way, also for who is ready just after the 8 hours. The others take the next one: " + Text(r5));
            check(Plan.WalkHours(200.0) + 2.0 * Rides.MinStand < Rides.LeavesWithin, w, $"the longest walk to a bus, {Plan.WalkHours(200.0):F2} h, ends long before its guests are let go");
        }

        /// <summary>One evening at a drop-off whose stop has several buses.</summary>
        private sealed class Crowd
        {
            public int NoRide, Trips, First;     // First: how many the first bus took
            public double Longest, LastHome, FirstLeft;
        }

        /// <summary>The buses of one stop and its guests, minute by minute, with the rules of the game: the board, the walk to the bus, the last call, and the next trip.
        /// <paramref name="comes"/>: with so many people a bus comes up at this hour. <paramref name="waits"/> false: without Home.Stay and LastHomeHold.</summary>
        private static Crowd Evening(int seed, (double hour, int people)[] comes, double expects, double rides, double comesAfter, bool waits, double early = 0.0)
        {
            // without the half hour a bus goes at MostHomeWait: for GoesHome the first guest has then waited longer
            Rides.Home Rule(Rides.Home h)
            {
                h.Longest += !waits && h.Longest >= Rides.MostHomeWait ? Rides.LastHomeHold : 0.0;
                return h;
            }
            const double Walk = 0.6, Step = 1.0 / 60.0;
            var random = new Random(seed);
            Rides.RideTimes t = Rides.FromRoad(expects * 182.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 22.0, t, true);
            var result = new Crowd();
            var off = new List<double>();    // when he got off
            var ends = new List<double>();   // when his day ends
            var plan = new List<double>();
            var there = new List<double>();
            var bus = new List<int>();       // -1: at the hill, -2: gone
            var called = new List<bool>();
            int n = comes.Length;
            var where = new Plan.At[n];
            var since = new double[n];
            var load = new int[n];
            bool[] came = new bool[n];
            double loaderSince = 0.0;
            int was = -1;
            var kept = new Board.Kept();
            if (early > 0.0)
            {
                off.Add(0.0);
                plan.Add(early);
                ends.Add(early);
                there.Add(double.PositiveInfinity);
                bus.Add(-1);
                called.Add(false);
            }
            for (double at = comes[0].hour; at < 60.0; at += Step)
            {
                double hour = at % 24.0;
                for (int b = 0; b < n; b++)
                {
                    if (!came[b] && at >= comes[b].hour)
                    {
                        came[b] = true;
                        where[b] = Plan.At.Hill;
                        since[b] = at;
                        for (int i = 0; i < comes[b].people; i++)
                        {
                            off.Add(at);
                            plan.Add(at + Math.Min(21.5 - at, 5.0 + 6.0 * random.NextDouble()));
                            ends.Add(plan[plan.Count - 1]);
                            there.Add(double.PositiveInfinity);
                            bus.Add(-1);
                            called.Add(false);
                        }
                    }
                    else if (came[b] && where[b] == Plan.At.Down && at - since[b] >= rides)
                    {
                        where[b] = Plan.At.Stop;
                        since[b] = at;
                        result.LastHome = load[b] > 0 ? at : result.LastHome;
                        load[b] = 0;
                    }
                    else if (came[b] && where[b] == Plan.At.Up && at - since[b] >= t.Up(hour))
                    {
                        where[b] = Plan.At.Hill;
                        since[b] = at;
                    }
                }
                var buses = new List<Fleet.Bus>();
                var of = new List<int>();
                var order = new List<int>();
                for (int b = 0; b < n; b++)
                    if (came[b])
                    {
                        buses.Add(new Fleet.Bus { Where = where[b], Able = true, HasPlace = true, CanStand = true, Home = load[b], Stood = at - since[b], Rest = where[b] == Plan.At.Down ? Math.Max(0.0, t.Down(hour) - at + since[b]) : 0.0 });
                        of.Add(b);
                        order.Add(b);
                    }
                int loader = Fleet.Loader(buses, order, Plan.At.Hill);
                if ((loader >= 0 ? of[loader] : -1) != was)
                {
                    was = loader >= 0 ? of[loader] : -1;
                    loaderSince = at;
                    for (int i = 0; i < there.Count; i++)
                        there[i] = bus[i] == -1 ? double.PositiveInfinity : there[i];
                }
                for (int k = 0; k < buses.Count; k++)
                {
                    Fleet.Bus b = buses[k];
                    b.Loads = k == loader;
                    b.Stood = k == loader ? Math.Min(b.Stood, at - loaderSince) : b.Stood;
                    buses[k] = b;
                }
                // the guests
                var home = new Rides.Home { Seats = 80 };
                int coming = 0, left = 0;
                var until = new List<double>();
                for (int i = 0; i < bus.Count; i++)
                {
                    if (bus[i] == -2 || bus[i] >= 0 && where[bus[i]] != Plan.At.Hill)
                        continue;
                    left++;
                    if (ends[i] > at)
                    {
                        home.Skiing++;
                        double rest = Math.Max(0.0, (called[i] ? ends[i] : plan[i]) - at);
                        until.Add(rest);
                        home.FirstIn = Rides.Sooner(home.FirstIn, rest);
                        home.LastIn = Math.Max(home.LastIn, rest);
                        continue;
                    }
                    if (bus[i] == -1 && there[i] <= at && loader >= 0 && load[of[loader]] < 80)
                    {
                        bus[i] = of[loader];
                        load[of[loader]]++;
                        Fleet.Bus b = buses[loader];
                        b.Home++;
                        buses[loader] = b;
                    }
                    if (bus[i] == -1 && Rides.EndsWait(at - ends[i], !double.IsInfinity(there[i]), true))
                    {
                        bus[i] = -2;
                        result.NoRide++;
                        result.Longest = Math.Max(result.Longest, at - ends[i]);
                        continue;
                    }
                    home.Ready++;
                    home.Waiting += bus[i] == -1 ? 1 : 0;
                    coming += bus[i] == -1 && !double.IsInfinity(there[i]) ? 1 : 0;
                    home.Longest = Math.Max(home.Longest, at - ends[i]);
                }
                if (left == 0 && Array.TrueForAll(came, c => c) && Array.TrueForAll(load, l => l == 0))
                    break;
                home.Ends = until;
                int id = loader >= 0 ? of[loader] + 1 : 0;
                Board.Next next = Fleet.NextHome(day, t, hour, home, buses, loader);
                if (!waits && loader >= 0 && next.Hour >= 0.0)
                {
                    double first = home.Ready > 0 ? hour - home.Longest : hour + home.FirstIn;
                    next.Hour = Math.Min(next.Hour, Board.NoSooner(Math.Max(Math.Max(hour, first + Rides.MostHomeWait), hour + Math.Max(0.0, Rides.MinStand - buses[loader].Stood))));
                }
                kept.Say(next, hour, id, home.Ready > 0);
                home.Held = kept.Left(hour, id, out home.Due);
                if (Fleet.CallsAll(day, t, hour, home, buses, loader))
                    for (int i = 0; i < bus.Count; i++)
                        if (bus[i] == -1 && !called[i] && ends[i] > at && at - off[i] >= 2.0)
                        {
                            called[i] = true;
                            ends[i] = Math.Min(ends[i], at + 0.2 + comesAfter * random.NextDouble());
                        }
                bool boards = true;
                if (loader >= 0)
                {
                    Rides.Home asks = home;
                    if (asks.Held > 0.0 && asks.Held <= Walk)
                    {
                        asks.Held = 0.0;
                        asks.Due = true;
                    }
                    asks.Stay = waits ? home.Waiting - coming : 0;
                    asks = Fleet.LeavesWith(t, hour, asks, buses, loader);
                    boards = Station.Boards(day, t, hour, buses[loader].Stood, buses[loader].Home + coming, Rule(asks));
                    for (int i = 0; i < bus.Count && boards && buses[loader].Home + coming < 80; i++)
                        if (bus[i] == -1 && ends[i] <= at && double.IsInfinity(there[i]))
                        {
                            there[i] = at + Walk;
                            coming++;
                        }
                }
                var people = new Rides.People { Seats = 80, Fetch = home.Waiting, Up = home.Ready + home.Skiing };
                if (!boards)
                {
                    home.Stay = waits ? home.Waiting - coming : 0;
                    home.Waiting = coming;
                }
                for (int k = 0; k < buses.Count; k++)
                {
                    int b = of[k];
                    if (where[b] != Plan.At.Hill && where[b] != Plan.At.Stop || Fleet.Decide(day, t, hour, true, people, Rule(home), buses, k, true, out _) != Rides.Order.Go)
                        continue;
                    if (where[b] == Plan.At.Hill && load[b] > 0)
                    {
                        if (result.Trips++ == 0)
                        {
                            result.First = load[b];
                            result.FirstLeft = at;
                        }
                        for (int i = 0; i < bus.Count; i++)
                            result.Longest = bus[i] == b ? Math.Max(result.Longest, at - ends[i]) : result.Longest;
                    }
                    for (int i = 0; i < bus.Count; i++)
                        bus[i] = bus[i] == b ? -2 : bus[i];
                    where[b] = where[b] == Plan.At.Hill ? Plan.At.Down : Plan.At.Up;
                    since[b] = at;
                    break;
                }
            }
            return result;
        }

        /// <summary>A bus at the drop-off does not leave people at the lodge for whom the other buses have no seat. Where the seats are enough, nothing changes. The one exception is a single bus
        /// with a guest who has waited 8 hours while others still ski: it takes guests for half an hour more.</summary>
        private static void Crowds(Func<bool, string, string, bool> check)
        {
            const string w = "bus crowd";
            const int Seeds = 20;
            (double, int)[] two = { (8.8, 80), (10.9, 73) }, four = { (8.8, 80), (10.9, 73), (11.5, 0), (12.0, 0) }, one = { (8.8, 80) }, less = { (8.8, 79) };
            // early: one guest of the save is ready at 05:22. slowest: the hours that a called guest needs at most
            foreach ((string what, (double, int)[] comes, double expects, double rides, double early, double slowest, int most, bool same) in new[]
            {
                ("153 guests, 2 buses", two, 1.5, 1.5, 0.0, 3.4, 2, false), ("153 guests, 2 buses, a jam", two, 2.1, 7.4, 0.0, 3.4, 2, false), ("154 guests, 2 buses, a jam, one of the save", two, 2.1, 7.4, 5.37, 3.4, 2, false),
                ("153 guests, 4 buses", four, 1.5, 1.5, 0.0, 3.4, 5, true), ("154 guests, 4 buses, one of the save", four, 1.5, 1.5, 5.37, 3.4, 5, true), ("80 guests, 1 bus", one, 2.1, 4.2, 0.0, 3.4, 1, true),
                ("80 guests, 1 bus, one of the save: the exception", less, 2.1, 4.2, 5.37, 3.4, 1, false),
            })
            {
                int none = 0, noneBefore = 0, trips = 0, tripsBefore = 0, least = int.MaxValue, other = 0;
                double longest = 0.0, later = 0.0;
                for (int seed = 0; seed < Seeds; seed++)
                {
                    Crowd was = Evening(seed, comes, expects, rides, slowest - 0.2, false, early), now = Evening(seed, comes, expects, rides, slowest - 0.2, true, early);
                    none += now.NoRide;
                    noneBefore += was.NoRide;
                    trips = Math.Max(trips, now.Trips);
                    tripsBefore = Math.Max(tripsBefore, was.Trips);
                    least = Math.Min(least, now.First);
                    longest = Math.Max(longest, now.Longest);
                    later = Math.Max(later, now.FirstLeft - was.FirstLeft);
                    other += now.Trips != was.Trips || now.First != was.First || now.FirstLeft != was.FirstLeft || now.LastHome != was.LastHome ? 1 : 0;
                }
                check(none == 0 && trips <= most && longest < Rides.MostHomeWait + Rides.LeavesWithin, w, FormattableString.Invariant(
                    $"{what}: {none} without a ride (before {noneBefore}), at most {trips} trips (before {tripsBefore}), the first bus takes at least {least}, the longest wait is {longest:F1} h"));
                check(later <= 0.6 + (early > 0.0 ? Rides.LastHomeHold : 0.0) + 0.05 && same == (other == 0), w, FormattableString.Invariant($"{what}: the first bus leaves at most {later:F2} h later, and {other} of {Seeds} evenings change"));
            }
            Rides.RideTimes t = Rides.FromRoad(2.1 * 182.0);
            double named = Rides.HomeBy(Rides.DayOf(true, 9.0, 22.0, t, true), t, 9.5, 0.0, new Rides.Home { Ready = 1, Skiing = 79, Seats = 80, Longest = 9.5 - 5.37, LastIn = 10.0, CoverIn = double.PositiveInfinity });
            check(named == Board.NoSooner(5.37 + Rides.MostHomeWait + Rides.LastHomeHold), w, "the board at the hill names the hour with the half hour: " + Rides.Clock(named));
            check(Rides.LastHomeHold + Plan.WalkHours(200.0) + 2.0 * Rides.MinStand < Rides.LeavesWithin, w, "the half hour for the last guests and the longest walk end before the people aboard are let go");
        }

        private static int Count(bool[] aboard, bool[] gone)
        {
            int n = 0;
            for (int i = 0; i < aboard.Length; i++)
                n += aboard[i] && !gone[i] ? 1 : 0;
            return n;
        }
    }
}
