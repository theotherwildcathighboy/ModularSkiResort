// SnowcatNight: the drives of all snowcats of one ski area in one night. Pure (Unity.Mathematics only), tests/TrailBatch runs it headless
// (TB-SN). It turns the tours of GroomCapacityRules into routes (SnowcatRoute): out of the bay, over the snow, up and down the lanes of
// each trail, home, and backward into the bay. Every place is a function of the seconds since the window began.
// The work is spread: Steps() hands back control after every small piece, and nothing is shown before it is done.
// Engine notes: EngineNotes/SnowcatNight.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A grooming shed as it stands: its origin and turn, the front of its lot (where the plan's ways begin), its machines.</summary>
    internal struct SnowcatShed
    {
        public float2 Origin;
        public float YawRad;
        public float2 Door;
        public int Groomers;
    }

    /// <summary>The bays of SkiGroomingShed (assets/blender/recipes/operations.py, SHED_CAT_ANCHORS and SHED_LAMP_ANCHORS).</summary>
    internal static class SnowcatBays
    {
        public const int Count = 4;

        /// <summary>A parked machine stands on the apron, its tail 0.85 m before its door (z 2.45), its nose to the road.</summary>
        public const float CatZ = 2.45f + 4.46f;

        public const float LampY = 5.90f, LampZ = 1.60f;

        /// <summary>The shed and its parking places, for a machine that passes: local x and z from, to.</summary>
        private const float ZoneX0 = -13.95f, ZoneX1 = 15.25f, ZoneZ0 = -10.90f, ZoneZ1 = 11.45f;

        /// <summary>The middle of bay k across the front (local x); bay 0 lies next to the workshop.</summary>
        public static float X(int bay) => 8.45f - 6.40f * bay;

        public static float2 World(in SnowcatShed s, float x, float z)
        {
            math.sincos(s.YawRad, out float sin, out float cos);
            return s.Origin + x * new float2(cos, -sin) + z * new float2(sin, cos);
        }

        public static float2 CatAt(in SnowcatShed s, int bay) => World(s, X(bay), CatZ);

        public static SnowcatBox Zone(in SnowcatShed s)
        {
            math.sincos(s.YawRad, out float sin, out float cos);
            return new SnowcatBox
            {
                Center = World(s, 0.5f * (ZoneX0 + ZoneX1), 0.5f * (ZoneZ0 + ZoneZ1)), Axis = new float2(cos, -sin),
                Half = 0.5f * new float2(ZoneX1 - ZoneX0, ZoneZ1 - ZoneZ0),
            };
        }
    }

    /// <summary>What a night is made from. Nothing here may change while Steps() runs.</summary>
    internal sealed class SnowcatNightInput
    {
        public GroomNetwork Net;
        public GroomPlan Plan;
        public List<GroomTour> Tours;                 // Shed = the index in Sheds
        public List<SnowcatShed> Sheds;
        public List<SnowcatBox> Boxes;                // buildings, stations, towers
        public List<GroomerCenterline.LiftPiece> Lifts;
        public Func<int, bool> Works;                 // the trail (the caller's index) has snow to groom
        public float WindowS;                         // from the first machine out to the last one home
    }

    /// <summary>One machine's night.</summary>
    internal sealed class SnowcatDrive
    {
        public int Shed, Bay;
        public SnowcatRoute Route;       // null: it stays in its bay
        public float StartS;             // after the window's begin
        public int Stops, Dropped;       // trails groomed; trails left out because the window is too short
        public float MeetS;              // seconds it still shares a place with another machine
        public float2 Bay2;
        public float BayYaw;

        public SnowcatPlace At(float t) => Route == null ? new SnowcatPlace { At = Bay2, YawRad = BayYaw } : Route.At(t - StartS);

        public float EndS => Route == null ? 0f : StartS + Route.DurationS;
    }

    internal sealed class SnowcatNight
    {
        /// <summary>The machine's outline (assets/import/vehicles/A/SkiGroomerA: 8.92 x 5.3 m), half of it.</summary>
        public const float HalfLengthM = 4.47f, HalfWidthM = 2.65f;

        /// <summary>It keeps its outline and this much away from a building or a tower.</summary>
        public const float KeepM = 0.6f;

        private const float BoxKeepM = HalfWidthM + KeepM;

        /// <summary>The middle of the machine stays this far inside a trail's edge.</summary>
        public const float EdgeM = HalfWidthM + 0.1f;

        /// <summary>On its way it keeps this far right of the middle, so two machines pass each other.</summary>
        public const float RightM = 3f;

        /// <summary>The slowest cruise is the speed of every other snowcat; a short window (night skiing) or a long tour raises it up to
        /// MaxCruiseMps (23 km/h, the top speed of a real one).</summary>
        public const float MaxCruiseMps = 6.4f;

        /// <summary>The cruise is chosen for a night this much shorter than the window: room to start one after another (s).</summary>
        private const float SlackS = 180f;

        /// <summary>When the cruise is raised to fit the window, the machines of a shed come home this long after each other (s).</summary>
        private const float HomeGapS = 30f;

        /// <summary>The starts leave this much of the window for waits on the way (s).</summary>
        private const float EndSpareS = 60f;

        private const float StartGapS = 12f, WaitStepS = 12f;
        private const int WaitTries = 40;
        private const float ApronMps = 1.6f, BackMps = 1.1f, NearShedMps = 2.4f, NearShedM = 32f;
        private const float OutM = 9f;           // straight out of the bay: the tail is clear of the neighbor's nose
        private const float LineUpZ = 20f;       // from here it backs into the bay
        private const float LineUpRadiusM = 4f;
        private const float CellM = 8f, PointM = 4f;
        private const int Slice = 192;

        private readonly SnowcatNightInput m_In;
        private readonly SnowcatBox[] m_Zones;
        private readonly Dictionary<int, Lane> m_Lanes = new Dictionary<int, Lane>();
        private readonly List<GroomLeg> m_Legs = new List<GroomLeg>();
        private readonly SnowcatTurn.Way[] m_Ways = new SnowcatTurn.Way[6];

        public readonly List<SnowcatDrive> Drives = new List<SnowcatDrive>();

        /// <summary>The trails (the caller's index) some machine works on or drives over tonight.</summary>
        public readonly HashSet<int> Trails = new HashSet<int>();

        public bool Done { get; private set; }

        public SnowcatNight(SnowcatNightInput input)
        {
            m_In = input;
            m_Zones = new SnowcatBox[input.Sheds.Count];
            for (int i = 0; i < m_Zones.Length; i++)
                m_Zones[i] = SnowcatBays.Zone(input.Sheds[i]);
        }

        /// <summary>The whole night in small pieces: enumerate it to the end.</summary>
        public IEnumerable<int> Steps()
        {
            // by place: the order the game lists the buildings in may change with a load
            var order = new List<int>();
            for (int s = 0; s < m_In.Sheds.Count; s++)
                order.Add(s);
            order.Sort((a, b) =>
            {
                float2 p = m_In.Sheds[a].Origin, q = m_In.Sheds[b].Origin;
                int c = p.x.CompareTo(q.x);
                return c != 0 ? c : p.y.CompareTo(q.y);
            });
            foreach (int s in order)
                for (int b = 0; b < math.min(SnowcatBays.Count, m_In.Sheds[s].Groomers); b++)
                    Drives.Add(new SnowcatDrive { Shed = s, Bay = b, Bay2 = SnowcatBays.CatAt(m_In.Sheds[s], b), BayYaw = m_In.Sheds[s].YawRad });
            var used = new int[m_In.Sheds.Count];
            foreach (GroomTour tour in m_In.Tours)
            {
                if (tour.Shed < 0 || tour.Shed >= used.Length)
                    continue;
                int bay = used[tour.Shed]++;
                SnowcatDrive drive = Drives.Find(d => d.Shed == tour.Shed && d.Bay == bay);
                if (drive == null)
                    continue;
                foreach (int k in Draw(drive, tour))
                    yield return k;
            }
            for (int i = 0; i < Drives.Count; i++)
                if (Drives[i].Route != null)
                    foreach (int k in Start(i))
                        yield return k;
            Done = true;
        }

        // ---------------------------------------------------------------------------------------- one machine's way

        /// <summary>The route of one tour. Trails without snow and trails it cannot reach over snow are left out. The cruise is the slowest
        /// that brings it home in time; when the fastest does not, it drives fewer lanes, then only a part of each trail, then fewer trails.</summary>
        private IEnumerable<int> Draw(SnowcatDrive drive, GroomTour tour)
        {
            var own = new GroomTour { Shed = tour.Shed };
            foreach (GroomStop stop in tour.Stops)
                if (!stop.NoRoute && m_In.Works(stop.Trail))
                    own.Stops.Add(stop);
            int all = own.Stops.Count;
            for (int less = 0; own.Stops.Count > 0; less++)
            {
                var route = new SnowcatRoute();
                foreach (int k in Trace(route, drive, own, less == 0, less < 2 ? 1f : less == 2 ? 0.75f : 0.5f))
                    yield return k;
                float window = m_In.WindowS - SlackS - HomeGapS * drive.Bay;
                float cruise = GroomerRules.SpeedMps;
                if (route.Drive(cruise) > window)
                {
                    float lo = cruise, hi = MaxCruiseMps;
                    yield return 0;
                    if (route.Drive(hi) <= window)
                    {
                        for (int i = 0; i < 6; i++)
                        {
                            float mid = 0.5f * (lo + hi);
                            if (route.Drive(mid) <= window)
                                hi = mid;
                            else
                                lo = mid;
                            yield return 0;
                        }
                        route.Drive(hi);
                    }
                }
                if (route.DurationS <= window)
                {
                    drive.Route = route;
                    drive.Stops = own.Stops.Count;
                    drive.Dropped = all - own.Stops.Count;
                    foreach (int t in m_Over)
                        Trails.Add(t);
                    yield break;
                }
                if (less > 2)
                    own.Stops.RemoveAt(own.Stops.Count - 1);
            }
            drive.Dropped = all;
        }

        private readonly HashSet<int> m_Over = new HashSet<int>();
        private readonly List<SnowcatBox> m_Door = new List<SnowcatBox>();   // what stands around the shed that a machine comes home to

        private IEnumerable<int> Trace(SnowcatRoute route, SnowcatDrive drive, GroomTour tour, bool allLanes, float reach)
        {
            SnowcatShed shed = m_In.Sheds[drive.Shed];
            m_Over.Clear();
            var trace = new SnowcatTrace(route, drive.Bay2, drive.BayYaw);
            trace.Straight(OutM, ApronMps);
            var line = new List<float2> { trace.At };
            for (int k = 0; k <= tour.Stops.Count; k++)
            {
                if (!GroomCapacityRules.Drive(m_In.Net, shed.Door, tour, k, m_Legs))
                    yield break;   // Draw leaves out what has no snow route
                float heading = 0f;
                foreach (GroomLeg leg in m_Legs)
                {
                    foreach (int s in Ready(leg.Trail))
                        yield return s;
                    AddLeg(line, leg);
                    heading = math.sign(leg.ToM - leg.FromM);
                }
                if (k == tour.Stops.Count)
                    break;
                GroomStop stop = tour.Stops[k];
                foreach (int s in Ready(stop.Trail))
                    yield return s;
                AddWork(line, stop, allLanes, reach, m_Legs.Count > 0 && m_Legs[m_Legs.Count - 1].Trail == stop.Trail ? heading : 0f);
                yield return line.Count;
            }
            // home: past the front of the shed, from the side it comes from
            float2 last = line[line.Count - 1];
            float x = SnowcatBays.X(drive.Bay), side = math.distancesq(last, SnowcatBays.World(shed, x - 12f, LineUpZ)) <
                                                       math.distancesq(last, SnowcatBays.World(shed, x + 12f, LineUpZ)) ? -1f : 1f;
            Join(line, SnowcatBays.World(shed, x + 9f * side, LineUpZ + 3f), default, 0f);
            float2 front = shed.Door;
            float CapAt(float2 p) => math.distancesq(p, front) < NearShedM * NearShedM ? NearShedMps : float.MaxValue;
            foreach (int s in trace.Follow(line, CapAt, Slice))
                yield return s;
            foreach (int s in LineUp(trace, shed, x))
                yield return s;
            trace.Stand(1.5f);
            float2 bay = drive.Bay2;
            trace.Straight(-math.dot(trace.At - bay, SnowcatTrace.Dir(shed.YawRad)), BackMps);
            trace.Stand(0.5f);
            yield return 0;
        }

        /// <summary>The way from where it is to the line in front of its bay, nose to the road, clear of the parked machines.</summary>
        private IEnumerable<int> LineUp(SnowcatTrace trace, SnowcatShed shed, float x)
        {
            m_Door.Clear();
            foreach (SnowcatBox b in m_In.Boxes)
                if (Meets(b, shed.Origin - 70f, shed.Origin + 70f))
                    m_Door.Add(b);
            foreach (SnowcatBox z in m_Zones)
                if (Meets(z, shed.Origin - 70f, shed.Origin + 70f))
                    m_Door.Add(z);
            SnowcatTurn.Way best = default;
            float least = float.PositiveInfinity, yaw = shed.YawRad;
            for (int far = 0; far < 5; far++)
            {
                float2 to = SnowcatBays.World(shed, x, LineUpZ + 3f * far);
                int n = SnowcatTurn.Ways(trace.At, trace.YawRad, to, yaw, LineUpRadiusM, m_Ways);
                for (int i = 0; i < n; i++)
                {
                    float cost = m_Ways[i].TotalM + 100f * Blocked(trace.At, trace.YawRad, m_Ways[i]);
                    if (cost < least)
                    {
                        least = cost;
                        best = m_Ways[i];
                    }
                    yield return i;
                }
            }
            for (int k = 0; k < 3; k++)
                trace.Bend(best.LengthM[k], best.Bend[k], NearShedMps);
        }

        /// <summary>The meters of a turn that lie in a building or in the parking places.</summary>
        private float Blocked(float2 at, float yaw, in SnowcatTurn.Way way)
        {
            float bad = 0f;
            for (int k = 0; k < 3; k++)
                for (float left = way.LengthM[k]; left > 1e-3f; left -= 1f)
                {
                    float m = math.min(1f, left);
                    at += m * SnowcatTrace.Dir(yaw + 0.5f * way.Bend[k] * m);
                    yaw += way.Bend[k] * m;
                    if (InBox(at, yaw))
                        bad += m;
                }
            return bad;
        }

        /// <summary>A corner or the middle of the machine's side lies in a building or in the parking places.</summary>
        private bool InBox(float2 at, float yaw)
        {
            float2 nose = SnowcatTrace.Dir(yaw), right = new float2(nose.y, -nose.x);
            for (int k = 0; k < 6; k++)
            {
                float2 p = at + (k % 3 - 1) * HalfLengthM * nose + (k < 3 ? -HalfWidthM : HalfWidthM) * right;
                foreach (SnowcatBox b in m_Door)
                    if (b.Holds(p, 0.4f))
                        return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------------------------- the trails

        /// <summary>A trail as the machines drive it: cells of CellM with the room beside lifts, buildings and towers.</summary>
        private sealed class Lane
        {
            public float2[] Pos;
            public float[] Width, Arc;
            public float LengthM;
            public List<float2>[] Blocked;   // per cell: the offsets from the middle (right positive) that are taken
        }

        /// <summary>Reads a trail's room once a night.</summary>
        private IEnumerable<int> Ready(int trail)
        {
            m_Over.Add(trail);
            if (m_Lanes.ContainsKey(trail))
                yield break;
            int own = m_In.Net.OfInput[trail];
            TrailShape shape = m_In.Net.Trails[own].Shape;
            var lane = new Lane { Pos = shape.Pos, Width = shape.Width, Arc = m_In.Net.Arc[own], LengthM = m_In.Net.LengthM[own] };
            lane.Blocked = new List<float2>[(int)math.ceil(lane.LengthM / CellM) + 1];
            m_Lanes[trail] = lane;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < shape.Count; i++)
            {
                lo = math.min(lo, shape.Pos[i] - 0.5f * shape.Width[i] - 12f);
                hi = math.max(hi, shape.Pos[i] + 0.5f * shape.Width[i] + 12f);
            }
            var boxes = new List<SnowcatBox>();
            foreach (SnowcatBox b in m_In.Boxes)
                if (Meets(b, lo, hi))
                    boxes.Add(b);
            foreach (SnowcatBox z in m_Zones)
                if (Meets(z, lo, hi))
                    boxes.Add(z);
            var lifts = new List<GroomerCenterline.LiftPiece>();
            foreach (GroomerCenterline.LiftPiece l in m_In.Lifts)
                if (math.all(math.max(l.A, l.B) + l.HalfM + 5f > lo) && math.all(math.min(l.A, l.B) - l.HalfM - 5f < hi) && math.distancesq(l.A, l.B) > 1f)
                    lifts.Add(l);
            yield return 0;
            if (boxes.Count + lifts.Count == 0)
                yield break;
            float along = math.cos(math.radians(GroomerCenterline.LiftAlongDeg));
            var raw = new List<float2>[lane.Blocked.Length];
            for (int c = 0; c < raw.Length; c++)
            {
                float2 p = At(lane, c * CellM, out float2 dir, out float width);
                float2 right = new float2(dir.y, -dir.x);
                float reach = 0.5f * width + 8f;
                foreach (GroomerCenterline.LiftPiece l in lifts)
                {
                    float2 ab = l.B - l.A;
                    float len = math.length(ab), side = math.dot(ab, right);
                    if (math.abs(math.dot(ab, dir)) < along * len)
                        continue;   // a crossing: driven straight under
                    float f = math.dot(p - l.A, dir) / math.dot(ab, dir);
                    if (f < 0f || f > 1f)
                        continue;
                    float y = math.dot(l.A - p, right) + f * side, keep = l.HalfM + HalfWidthM + 0.5f;
                    if (math.abs(y) < reach)
                        (raw[c] ??= new List<float2>()).Add(new float2(y - keep, y + keep));
                }
                foreach (SnowcatBox b in boxes)
                {
                    float y0 = -reach, y1 = reach;
                    if (b.Cut(p, right, BoxKeepM, ref y0, ref y1))
                        (raw[c] ??= new List<float2>()).Add(new float2(y0, y1));
                }
                if (c % 24 == 23)
                    yield return c;
            }
            // a cell takes its neighbors' too: the machine is longer than a cell and needs room to swing
            for (int c = 0; c < raw.Length; c++)
                for (int k = math.max(0, c - 1); k <= math.min(raw.Length - 1, c + 1); k++)
                    if (raw[k] != null)
                        (lane.Blocked[c] ??= new List<float2>()).AddRange(raw[k]);
            yield return 0;
        }

        private static bool Meets(in SnowcatBox b, float2 lo, float2 hi)
        {
            float r = math.length(b.Half);
            return math.all(b.Center + r > lo) && math.all(b.Center - r < hi);
        }

        /// <summary>The middle of a trail at an arc length, its direction (toward greater arcs) and its width.</summary>
        private static float2 At(Lane lane, float s, out float2 dir, out float width)
        {
            s = math.clamp(s, 0f, lane.LengthM);
            int k = TrailRules.SegmentAt(lane.Arc, s);
            float seg = lane.Arc[k + 1] - lane.Arc[k], f = seg > 0f ? (s - lane.Arc[k]) / seg : 0f;
            width = math.lerp(lane.Width[k], lane.Width[k + 1], f);
            float2 ahead = TrailRules.PointAt(lane.Pos, lane.Arc, math.min(lane.LengthM, s + 6f)) - TrailRules.PointAt(lane.Pos, lane.Arc, math.max(0f, s - 6f));
            dir = math.normalizesafe(ahead, math.normalizesafe(lane.Pos[lane.Pos.Length - 1] - lane.Pos[0], new float2(0f, 1f)));
            return math.lerp(lane.Pos[k], lane.Pos[k + 1], f);
        }

        /// <summary>The offset nearest to <paramref name="want"/> that is on the trail and clear of what stands or hangs there; false when
        /// there is none (then it drives where it wanted to).</summary>
        private static bool Clear(Lane lane, float s, float width, float want, out float offset)
        {
            float room = math.max(0f, 0.5f * width - EdgeM);
            offset = want = math.clamp(want, -room, room);
            List<float2> taken = lane.Blocked[math.clamp((int)math.round(s / CellM), 0, lane.Blocked.Length - 1)];
            if (taken == null)
                return true;
            float best = float.PositiveInfinity;
            void Try(float y)
            {
                if (math.abs(y) > room || math.abs(y - want) >= best)
                    return;
                foreach (float2 t in taken)
                    if (y > t.x + 1e-3f && y < t.y - 1e-3f)
                        return;
                best = math.abs(y - want);
            }
            float found = want;
            Try(want);
            if (best > 0f)
                foreach (float2 t in taken)
                {
                    float was = best;
                    Try(t.x);
                    if (best < was)
                        found = t.x;
                    was = best;
                    Try(t.y);
                    if (best < was)
                        found = t.y;
                }
            offset = found;
            return best < float.PositiveInfinity;
        }

        private static float2 PointOn(Lane lane, float s, float share, float shift)
        {
            float2 p = At(lane, s, out float2 dir, out float width);
            Clear(lane, s, width, share * width + shift, out float y);
            return p + y * new float2(dir.y, -dir.x);
        }

        /// <summary>A run along a trail from one arc to another at an offset (a share of the width plus meters, right of rising arcs).</summary>
        private void AddRun(List<float2> line, Lane lane, float from, float to, float share, float shift)
        {
            float len = math.abs(to - from), sign = to >= from ? 1f : -1f;
            if (len < 1f)
                return;
            // it swings in: the first meters are cut when it comes from the side
            float2 first = PointOn(lane, from, share, shift), last = line[line.Count - 1];
            At(lane, from, out float2 dir, out _);
            float gap = math.distance(first, last), skip = 0f;
            if (math.dot(first - last, sign * dir) < 0.8f * gap)
                skip = math.min(math.min(0.4f * len, 1.2f * gap), 24f);
            Join(line, PointOn(lane, from + sign * skip, share, shift), sign * dir, gap);
            int n = math.max(1, (int)math.ceil((len - skip) / PointM));
            for (int i = 1; i <= n; i++)
                line.Add(PointOn(lane, from + sign * math.lerp(skip, len, (float)i / n), share, shift));
        }

        private void AddLeg(List<float2> line, GroomLeg leg)
        {
            float sign = math.sign(leg.ToM - leg.FromM);
            AddRun(line, m_Lanes[leg.Trail], leg.FromM, leg.ToM, 0f, sign * RightM);
        }

        /// <summary>The lanes of one stop: up on the right half, down on the left, each turn half the width wide, and out where it came in.
        /// Machines that share a trail take one stretch after another of it, so they do not work beside each other.</summary>
        private void AddWork(List<float2> line, GroomStop stop, bool allLanes, float reach, float heading)
        {
            Lane lane = m_Lanes[stop.Trail];
            float whole = math.max(0.05f, m_In.Plan.Share[stop.Trail]);
            float a = math.clamp(m_In.Plan.FromM[stop.Trail], 0f, lane.LengthM), b = math.clamp(m_In.Plan.ToM[stop.Trail], 0f, lane.LengthM);
            float len = b - a;
            b = a + len * math.saturate(stop.ToShare / whole);
            a += len * math.saturate(stop.FromShare / whole);
            if (!(b - a >= 24f))
            {
                float mid = math.clamp(0.5f * (a + b), 12f, math.max(12f, lane.LengthM - 12f));
                a = math.max(0f, mid - 12f);
                b = math.min(lane.LengthM, mid + 12f);
            }
            while (b - a > 48f && Shut(lane, a))
                a += CellM;
            while (b - a > 48f && Shut(lane, b))
                b -= CellM;
            float entry = math.clamp(stop.EntryM, a, b), room = math.max(24f, reach * (b - a));
            if (room < b - a)
            {
                a = math.clamp(entry - 0.5f * room, a, b - room);
                b = a + room;
            }
            int pairs = allLanes ? math.max(1, (int)math.round(stop.WorkM / (2f * (b - a)))) : 1;
            float LaneAt(int k) => (k + 0.5f) / (2 * pairs) - 0.5f;
            float e = math.clamp(stop.EntryM, a, b);
            if (math.abs(e - stop.EntryM) > 1f)
                AddRun(line, lane, stop.EntryM, e, 0f, math.sign(e - stop.EntryM) * RightM);
            // on from the way it came, else toward the farther end
            bool up = heading != 0f && (heading > 0f ? b - e : e - a) > 30f ? heading > 0f : b - e >= e - a;
            float near = up ? a : b, far = up ? b : a;
            int First(int i) => up ? 2 * pairs - 1 - i : i;
            int Second(int i) => up ? pairs - 1 - i : pairs + i;
            for (int i = 0; i < pairs; i++)
            {
                AddRun(line, lane, i == 0 ? e : near, far, LaneAt(First(i)), 0f);
                AddRun(line, lane, far, near, LaneAt(Second(i)), 0f);
            }
            if (math.abs(e - near) > 12f)
                AddRun(line, lane, near, e, LaneAt(First(0)), 0f);
            if (math.abs(e - stop.EntryM) > 1f)
                AddRun(line, lane, e, stop.EntryM, 0f, math.sign(stop.EntryM - e) * RightM);
        }

        /// <summary>No room at all across the trail here (a station over its whole width).</summary>
        private static bool Shut(Lane lane, float s)
        {
            At(lane, s, out _, out float width);
            return !Clear(lane, s, width, 0f, out _);
        }

        // ---------------------------------------------------------------------------------------- off the trails

        private readonly List<float2> m_Nodes = new List<float2>();
        private readonly List<SnowcatBox> m_Near = new List<SnowcatBox>(), m_Active = new List<SnowcatBox>();

        /// <summary>The way from the line's end to a point, around the buildings between them: the shortest way over the corners of the
        /// boxes it would meet. Straight when there is no way around.</summary>
        private void Join(List<float2> line, float2 to, float2 dir, float gap)
        {
            float2 from = line[line.Count - 1];
            if (math.distancesq(from, to) < 1f)
                return;
            const float keep = BoxKeepM, corner = BoxKeepM + 0.4f;
            m_Near.Clear();
            m_Active.Clear();
            float2 lo = math.min(from, to) - 60f, hi = math.max(from, to) + 60f;
            foreach (SnowcatBox b in m_In.Boxes)
                if (Meets(b, lo, hi) && !b.Holds(from, keep) && !b.Holds(to, keep))
                    m_Near.Add(b);
            foreach (SnowcatBox z in m_Zones)
                if (Meets(z, lo, hi) && !z.Holds(from, keep) && !z.Holds(to, keep))
                    m_Near.Add(z);
            m_Nodes.Clear();
            m_Nodes.Add(from);
            m_Nodes.Add(to);
            List<int> way = null;
            for (int round = 0; round < 12; round++)
            {
                way = Shortest(keep);
                if (way == null)
                    break;
                bool met = false;
                for (int i = m_Near.Count - 1; i >= 0; i--)
                {
                    bool hit = false;
                    for (int k = 1; k < way.Count && !hit; k++)
                        hit = m_Near[i].Crosses(m_Nodes[way[k - 1]], m_Nodes[way[k]], keep);
                    if (!hit)
                        continue;
                    met = true;
                    m_Active.Add(m_Near[i]);
                    for (int k = 0; k < 4; k++)
                        m_Nodes.Add(m_Near[i].Corner(k, corner));
                    m_Near.RemoveAt(i);
                }
                if (!met)
                    break;
            }
            if (way != null)
                for (int k = 1; k < way.Count - 1; k++)
                    AddTo(line, m_Nodes[way[k]]);
            AddTo(line, to);
        }

        private static void AddTo(List<float2> line, float2 to)
        {
            float2 from = line[line.Count - 1];
            int n = math.max(1, (int)math.ceil(math.distance(from, to) / PointM));
            for (int i = 1; i <= n; i++)
                line.Add(math.lerp(from, to, (float)i / n));
        }

        /// <summary>The shortest way from node 0 to node 1 clear of the active boxes, or null.</summary>
        private List<int> Shortest(float keep)
        {
            int n = m_Nodes.Count;
            var dist = new float[n];
            var before = new int[n];
            var done = new bool[n];
            for (int i = 1; i < n; i++)
                dist[i] = float.PositiveInfinity;
            while (true)
            {
                int at = -1;
                for (int i = 0; i < n; i++)
                    if (!done[i] && dist[i] < float.PositiveInfinity && (at < 0 || dist[i] < dist[at]))
                        at = i;
                if (at < 0)
                    return null;
                if (at == 1)
                    break;
                done[at] = true;
                for (int i = 1; i < n; i++)
                {
                    float d = dist[at] + math.distance(m_Nodes[at], m_Nodes[i]);
                    if (done[i] || d >= dist[i])
                        continue;
                    bool free = true;
                    foreach (SnowcatBox b in m_Active)
                        if (b.Crosses(m_Nodes[at], m_Nodes[i], keep))
                        {
                            free = false;
                            break;
                        }
                    if (!free)
                        continue;
                    dist[i] = d;
                    before[i] = at;
                }
            }
            var way = new List<int>();
            for (int i = 1; i != 0; i = before[i])
                way.Add(i);
            way.Add(0);
            way.Reverse();
            return way;
        }

        // ---------------------------------------------------------------------------------------- together

        /// <summary>When machine i leaves: one after another, and late enough that it meets none of those before it in one place.</summary>
        private IEnumerable<int> Start(int i)
        {
            SnowcatDrive me = Drives[i];
            float best = float.PositiveInfinity, at = 0f, first = StartGapS * i, cruise = me.Route.CruiseMps, faster = cruise, bestCruise = cruise;
            for (int k = 0; best > 0f; k++)
            {
                float spare = math.max(0f, m_In.WindowS - EndSpareS - me.Route.DurationS);
                if (k > WaitTries || (k > 0 && me.StartS >= spare))
                {
                    // every start of this speed meets somebody: a little faster shifts the way home
                    if (faster >= MaxCruiseMps || faster > 1.15f * cruise)
                        break;
                    faster = math.min(MaxCruiseMps, faster * 1.04f);
                    me.Route.Drive(faster);
                    k = 0;
                    yield return i;
                }
                me.StartS = math.min(first + k * WaitStepS, spare);
                float meet = 0f;
                for (int j = 0; j < Drives.Count && meet < best; j++)
                {
                    if (j == i)
                        continue;
                    // a machine whose start is not set yet stands in its bay
                    meet += Meet(me, Drives[j], j > i, out _);
                    yield return j;
                }
                if (meet < best)
                {
                    best = meet;
                    at = me.StartS;
                    bestCruise = me.Route.CruiseMps;
                }
            }
            me.StartS = at;
            cruise = bestCruise;
            me.Route.Drive(cruise);
            // still one: it waits on its way, a little before the place, as long as that puts the meeting off
            float met = float.PositiveInfinity;
            for (int j = 0; j < Drives.Count && best > 0f; j++)
                if (j != i)
                {
                    Meet(me, Drives[j], j > i, out float t);
                    met = math.min(met, t);
                    yield return j;
                }
            for (int round = 0; round < 8 && met < float.PositiveInfinity; round++)
            {
                float late = met, holdAt = 0f, holdS = 0f;
                for (int back = 0; back < 4; back++)
                    for (int wait = 1; wait <= 4; wait++)
                    {
                        float t = met - me.StartS - 8f - 14f * back;
                        if (t < 12f)
                            continue;
                        int p = me.Route.Hold(t, 9f * wait, out float cap);
                        me.Route.Drive(cruise);
                        float then = me.EndS <= m_In.WindowS ? float.PositiveInfinity : 0f;
                        for (int j = 0; j < Drives.Count && then > late + 1f; j++)
                            if (j != i)
                            {
                                Meet(me, Drives[j], j > i, out float first1);
                                then = math.min(then, first1);
                                yield return j;
                            }
                        me.Route.Unhold(p, cap);
                        me.Route.Drive(cruise);
                        if (then > late + 1f)
                        {
                            late = then;
                            holdAt = t;
                            holdS = 9f * wait;
                        }
                        yield return wait;
                    }
                if (holdS <= 0f)
                    break;
                me.Route.Hold(holdAt, holdS, out _);
                me.Route.Drive(cruise);
                met = late;
            }
            me.MeetS = 0f;
            for (int j = 0; j < Drives.Count && met < float.PositiveInfinity; j++)
                if (j != i)
                {
                    me.MeetS += Meet(me, Drives[j], j > i, out _);
                    yield return j;
                }
        }

        /// <summary>The seconds two machines overlap, and when that begins (after the window's begin).</summary>
        private static float Meet(SnowcatDrive a, SnowcatDrive b, bool bStays, out float first)
        {
            first = float.PositiveInfinity;
            float end = bStays || b.Route == null ? a.EndS : math.max(a.EndS, b.EndS), sum = 0f;
            float start = a.StartS;
            for (float t = start; t < end;)
            {
                SnowcatPlace p = a.At(t), q = bStays ? new SnowcatPlace { At = b.Bay2, YawRad = b.BayYaw } : b.At(t);
                float d = math.distance(p.At, q.At), clear = d - 2f * (HalfLengthM + HalfWidthM);
                float step = math.max(0.5f, clear / (2f * MaxCruiseMps));
                if (d < 2f * HalfLengthM + 2f && Touch(p, q))
                {
                    sum += step;
                    first = math.min(first, t);
                }
                t += step;
            }
            return sum;
        }

        /// <summary>The two outlines overlap (with 0.2 m of air).</summary>
        public static bool Touch(in SnowcatPlace p, in SnowcatPlace q)
        {
            float2 f = SnowcatTrace.Dir(p.YawRad), g = SnowcatTrace.Dir(q.YawRad), d = q.At - p.At;
            float2 fr = new float2(f.y, -f.x), gr = new float2(g.y, -g.x);
            const float l = HalfLengthM + 0.1f, w = HalfWidthM + 0.1f;
            bool Apart(float2 axis) =>
                math.abs(math.dot(d, axis)) > l * math.abs(math.dot(f, axis)) + w * math.abs(math.dot(fr, axis)) +
                l * math.abs(math.dot(g, axis)) + w * math.abs(math.dot(gr, axis));
            return !(Apart(f) || Apart(fr) || Apart(g) || Apart(gr));
        }
    }
}
