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
        public List<SnowcatBox> Boxes;                // everything solid: buildings, towers, props, features, trees, fences
        public List<SnowcatPipe> Pipes;               // halfpipes (their walls are not in Boxes)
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
        public float TouchM;             // meters of its route on which its outline touches something
        public float2 Bay2;
        public float BayYaw;

        public SnowcatPlace At(float t) => Route == null ? new SnowcatPlace { At = Bay2, YawRad = BayYaw } : Route.At(t - StartS);

        public float EndS => Route == null ? 0f : StartS + Route.DurationS;
    }

    internal sealed class SnowcatNight
    {
        /// <summary>The machine's outline (assets/import/vehicles/A/SkiGroomerA: 8.92 x 5.3 m), half of it.</summary>
        public const float HalfLengthM = 4.47f, HalfWidthM = 2.65f;

        /// <summary>It keeps its outline and this much away from everything solid.</summary>
        public const float KeepM = 0.6f;

        public const float BoxKeepM = HalfWidthM + KeepM;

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
        private const float CellM = 8f, PointM = 4f;
        private const float TurnBackM = 80f;     // the lanes end at most this much earlier where something stands in the turn
        private const float TurnInM = 16f;       // it is in its lane this far after the lane's begin, at most
        private const float TurnFarM = 30f;      // farther away it drives to the lane first
        private const int Slice = 192;

        private readonly SnowcatNightInput m_In;
        private readonly SnowcatSpace m_Space = new SnowcatSpace();
        private readonly Dictionary<int, SnowcatLane> m_Lanes = new Dictionary<int, SnowcatLane>();
        private readonly List<GroomLeg> m_Legs = new List<GroomLeg>();
        private readonly SnowcatTurnPlan m_Turn;
        private readonly SnowcatMend m_Mend;
        private readonly List<float3> m_Targets = new List<float3>();

        public readonly List<SnowcatDrive> Drives = new List<SnowcatDrive>();

        /// <summary>The trails (the caller's index) some machine works on or drives over tonight.</summary>
        public readonly HashSet<int> Trails = new HashSet<int>();

        public bool Done { get; private set; }

        /// <summary>The places where a machine got a new piece of way, and those where there is none.</summary>
        public int Mended => m_Mend.Mended;
        public int Unmended => m_Mend.Failed;

        /// <summary>The trails with a place too narrow to pass what stands there: the machines take the middle.</summary>
        public int NarrowTrails
        {
            get
            {
                int n = 0;
                foreach (SnowcatLane lane in m_Lanes.Values)
                    n += lane.Narrow > 0 ? 1 : 0;
                return n;
            }
        }

        public SnowcatNight(SnowcatNightInput input)
        {
            m_In = input;
            m_Turn = new SnowcatTurnPlan(m_Space);
            m_Mend = new SnowcatMend(m_Space);
        }

        /// <summary>The whole night in small pieces: enumerate it to the end.</summary>
        public IEnumerable<int> Steps()
        {
            foreach (int k in Fill())
                yield return k;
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

        /// <summary>What stands on a shed's own lot is not in the machines' way: they are parked between it.</summary>
        private IEnumerable<int> Fill()
        {
            var zones = new SnowcatBox[m_In.Sheds.Count];
            for (int i = 0; i < zones.Length; i++)
                m_Space.Add(zones[i] = SnowcatBays.Zone(m_In.Sheds[i]), true);
            for (int i = 0; i < m_In.Boxes.Count; i++)
            {
                bool own = false;
                foreach (SnowcatBox z in zones)
                    own |= z.Holds(m_In.Boxes[i].Center, 0f);
                if (!own)
                    m_Space.Add(m_In.Boxes[i]);
                if (i % 64 == 63)
                    yield return i;
            }
            foreach (SnowcatPipe p in m_In.Pipes)
                for (int side = -1; side <= 1; side += 2)
                    m_Space.Add(p.Wall(side));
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
                foreach (int k in Trace(route, drive, own, less == 0, less < 2 ? 1f : math.max(0.25f, 1.25f - 0.25f * less)))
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
                    foreach (int k in Touches(route, 1))
                        yield return k;
                    drive.TouchM = m_TouchM;
                    yield break;
                }
                if (less > 3)
                    own.Stops.RemoveAt(own.Stops.Count - 1);
            }
            drive.Dropped = all;
        }

        private readonly HashSet<int> m_Over = new HashSet<int>();

        private IEnumerable<int> Trace(SnowcatRoute route, SnowcatDrive drive, GroomTour tour, bool allLanes, float reach)
        {
            SnowcatShed shed = m_In.Sheds[drive.Shed];
            m_Over.Clear();
            float2 front = shed.Door;
            m_CapAt = p => math.distancesq(p, front) < NearShedM * NearShedM ? NearShedMps : float.MaxValue;
            var trace = m_Trace = new SnowcatTrace(route, drive.Bay2, drive.BayYaw);
            trace.Straight(OutM, ApronMps);
            List<float2> line = m_Line;
            line.Clear();
            line.Add(trace.At);
            for (int k = 0; k <= tour.Stops.Count; k++)
            {
                if (!GroomCapacityRules.Drive(m_In.Net, shed.Door, tour, k, m_Legs))
                    yield break;   // Draw leaves out what has no snow route
                float heading = 0f;
                foreach (GroomLeg leg in m_Legs)
                {
                    foreach (int s in Ready(leg.Trail))
                        yield return s;
                    foreach (int s in AddLeg(leg))
                        yield return s;
                    heading = math.sign(leg.ToM - leg.FromM);
                }
                if (k == tour.Stops.Count)
                    break;
                GroomStop stop = tour.Stops[k];
                foreach (int s in Ready(stop.Trail))
                    yield return s;
                foreach (int s in AddWork(stop, allLanes, reach, m_Legs.Count > 0 && m_Legs[m_Legs.Count - 1].Trail == stop.Trail ? heading : 0f))
                    yield return s;
            }
            // home: past the front of the shed, from the side it comes from
            float2 last = line[line.Count - 1];
            float x = SnowcatBays.X(drive.Bay), side = math.distancesq(last, SnowcatBays.World(shed, x - 12f, LineUpZ)) <
                                                       math.distancesq(last, SnowcatBays.World(shed, x + 12f, LineUpZ)) ? -1f : 1f;
            foreach (int s in m_Space.Way(line, SnowcatBays.World(shed, x + 9f * side, LineUpZ + 3f), BoxKeepM))
                yield return s;
            foreach (int s in Follow())
                yield return s;
            foreach (int s in m_Mend.Run(route, 0))
                yield return s;
            // the line in front of its bay, nose to the road, clear of the parked machines
            m_Targets.Clear();
            for (int far = 0; far < 5; far++)
                m_Targets.Add(new float3(SnowcatBays.World(shed, x, LineUpZ + 3f * far), shed.YawRad));
            foreach (int s in m_Turn.Find(trace.At, trace.YawRad, m_Targets))
                yield return s;
            m_Turn.Drive(trace, NearShedMps);
            trace.Stand(1.5f);
            float2 bay = drive.Bay2;
            trace.Straight(-math.dot(trace.At - bay, SnowcatTrace.Dir(shed.YawRad)), BackMps);
            trace.Stand(0.5f);
            yield return 0;
        }

        private SnowcatTrace m_Trace;                              // the route that is being drawn
        private readonly List<float2> m_Line = new List<float2>();   // what it still has to drive
        private Func<float2, float> m_CapAt;
        private static readonly float[] s_AheadM = { SnowcatTrace.AheadM, 5.5f, 4f };
        private float m_TouchM;

        /// <summary>Drives the line so far; the next one begins where the machine then stands.</summary>
        private IEnumerable<int> Follow()
        {
            // it cuts the corners of its line a little; where it touches something then, it steers closer to the line
            m_Trace.Mark();
            float least = float.PositiveInfinity;
            int best = 0;
            for (int i = 0; i <= s_AheadM.Length && least > 0f; i++)
            {
                if (i > 0)
                    m_Trace.Back();
                int way = i < s_AheadM.Length ? i : best;
                foreach (int k in m_Trace.Follow(m_Line, m_CapAt, Slice, s_AheadM[way]))
                    yield return k;
                if (i == s_AheadM.Length)
                    break;
                foreach (int k in Touches(m_Trace.Route, m_Trace.SinceMark()))
                    yield return k;
                if (m_TouchM < least)
                {
                    least = m_TouchM;
                    best = i;
                }
            }
            m_Line.Clear();
            m_Line.Add(m_Trace.At);
        }

        /// <summary>The meters (m_TouchM) of a route from its point <paramref name="from"/> on which the outline touches something (0 where there is room).</summary>
        private IEnumerable<int> Touches(SnowcatRoute r, int from)
        {
            m_TouchM = 0f;
            for (int i = math.max(1, from); i < r.Count; i++)
            {
                float2 a = r.PointOf(i - 1), b = r.PointOf(i);
                if (!a.Equals(b) && m_Space.Hits(SnowcatSpace.Outline(b, r.YawOf(i), 0f), false))
                    m_TouchM += math.distance(a, b);
                if (i % 48 == 0)
                    yield return i;
            }
        }

        // ---------------------------------------------------------------------------------------- the trails

        /// <summary>Reads a trail's room once a night.</summary>
        private IEnumerable<int> Ready(int trail)
        {
            m_Over.Add(trail);
            if (m_Lanes.ContainsKey(trail))
                yield break;
            int own = m_In.Net.OfInput[trail];
            TrailShape shape = m_In.Net.Trails[own].Shape;
            var lane = new SnowcatLane(shape.Pos, shape.Width, m_In.Net.Arc[own]);
            m_Lanes[trail] = lane;
            yield return 0;
            foreach (int k in lane.Read(m_Space, m_In.Lifts, m_In.Pipes))
                yield return k;
        }

        /// <summary>A run along a trail from one arc to another at an offset (a share of the width plus meters, right of rising arcs).</summary>
        private IEnumerable<int> AddRun(SnowcatLane lane, float from, float to, float share, float shift)
        {
            foreach (int k in lane.Draw(share, shift))
                yield return k;
            // in pieces, where the line goes across between two things
            float at = from, sign = to >= from ? 1f : -1f;
            for (float cross = lane.NextCross(at, to, share, shift); !float.IsNaN(cross); cross = lane.NextCross(at, to, share, shift))
            {
                foreach (int k in AddPiece(lane, at, cross - sign * 0.01f, share, shift))
                    yield return k;
                at = cross + sign * 0.01f;
            }
            foreach (int k in AddPiece(lane, at, to, share, shift))
                yield return k;
        }

        private IEnumerable<int> AddPiece(SnowcatLane lane, float from, float to, float share, float shift)
        {
            float len = math.abs(to - from), sign = to >= from ? 1f : -1f, skip = 0f;
            if (len < 1f)
                yield break;
            List<float2> line = m_Line;
            float2 first = lane.Point(from, share, shift), last = line[line.Count - 1], dir = sign * lane.Dir(from);
            float2 heading = line.Count > 1 ? math.normalizesafe(last - line[line.Count - 2], dir) : SnowcatTrace.Dir(m_Trace.YawRad);
            float gap = math.distance(first, last);
            if (math.dot(heading, dir) > 0.7f && (gap < 2f || math.dot(first - last, dir) > 0.8f * gap))
            {
                foreach (int k in m_Space.Way(line, first, BoxKeepM))
                    yield return k;
            }
            else
            {
                foreach (int k in Follow())
                    yield return k;
                float most = math.min(0.4f * len, TurnInM);
                if (gap < TurnFarM)
                    foreach (int k in m_Turn.Find(m_Trace.At, m_Trace.YawRad, InLane(lane, from, sign, share, shift, 0f, most)))
                        yield return k;
                if (!(gap < TurnFarM) || (m_Turn.TouchM > 0f && gap > 6f))
                {
                    // too far for a turn, or something stands between: there first, or as near as leaves room for the turn
                    foreach (int k in m_Space.Way(line, first, BoxKeepM))
                        yield return k;
                    int cut = 0;
                    float touch = float.PositiveInfinity;
                    for (int c = 0; c < 5 && line.Count - c > 1 && touch > 0f; c++)
                    {
                        float2 p = line[line.Count - 1 - c], h = p - line[line.Count - 2 - c];
                        foreach (int k in m_Turn.Find(p, math.atan2(h.x, h.y), InLane(lane, from, sign, share, shift, 0f, most)))
                            yield return k;
                        if (m_Turn.TouchM < touch)
                        {
                            touch = m_Turn.TouchM;
                            cut = c;
                        }
                    }
                    line.RemoveRange(line.Count - cut, cut);
                    foreach (int k in Follow())
                        yield return k;
                    foreach (int k in m_Turn.Find(m_Trace.At, m_Trace.YawRad, InLane(lane, from, sign, share, shift, 0f, most)))
                        yield return k;
                }
                m_Turn.Drive(m_Trace, float.MaxValue);
                line.Clear();
                line.Add(m_Trace.At);
                skip = m_Turn.Target * PointM;
            }
            int n = math.max(1, (int)math.ceil((len - skip) / PointM));
            for (int i = 1; i <= n; i++)
                line.Add(lane.Point(from + sign * math.lerp(skip, len, (float)i / n), share, shift));
            yield return n;
        }

        /// <summary>The places where a machine may turn into a lane: every PointM from its begin.</summary>
        private List<float3> InLane(SnowcatLane lane, float from, float sign, float share, float shift, float first, float most)
        {
            m_Targets.Clear();
            for (float m = first; m <= most; m += PointM)
                m_Targets.Add(PoseIn(lane, from + sign * m, sign, share, shift));
            return m_Targets;
        }

        private static float3 PoseIn(SnowcatLane lane, float s, float sign, float share, float shift)
        {
            float2 d = sign * (lane.Point(s + 2f, share, shift) - lane.Point(s - 2f, share, shift));
            return new float3(lane.Point(s, share, shift), math.atan2(d.x, d.y));
        }

        private IEnumerable<int> AddLeg(GroomLeg leg) =>
            AddRun(m_Lanes[leg.Trail], leg.FromM, leg.ToM, 0f, math.sign(leg.ToM - leg.FromM) * RightM);

        /// <summary>The lanes of one stop: up on the right half, down on the left, each turn half the width wide, and out where it came in.
        /// Machines that share a trail take one stretch after another of it, so they do not work beside each other.</summary>
        private IEnumerable<int> AddWork(GroomStop stop, bool allLanes, float reach, float heading)
        {
            SnowcatLane lane = m_Lanes[stop.Trail];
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
            while (b - a > 48f && lane.Shut(a))
                a += CellM;
            while (b - a > 48f && lane.Shut(b))
                b -= CellM;
            float entry = math.clamp(stop.EntryM, a, b), room = math.max(24f, reach * (b - a));
            if (room < b - a)
            {
                a = math.clamp(entry - 0.5f * room, a, b - room);
                b = a + room;
            }
            int pairs = allLanes ? math.max(1, (int)math.round(stop.WorkM / (2f * (b - a)))) : 1;
            float LaneAt(int k) => (k + 0.5f) / (2 * pairs) - 0.5f;
            for (int k = 0; k < 2 * pairs; k++)
                foreach (int s in lane.Draw(LaneAt(k), 0f))
                    yield return s;
            float e = math.clamp(stop.EntryM, a, b);
            // on from the way it came, else toward the farther end
            bool up = heading != 0f && (heading > 0f ? b - e : e - a) > 30f ? heading > 0f : b - e >= e - a;
            int First(int i) => up ? 2 * pairs - 1 - i : i;
            int Second(int i) => up ? pairs - 1 - i : pairs + i;
            // the turns: over at the far end, back at the near one
            float sign = up ? 1f : -1f, near = up ? a : b, far = up ? b : a, back = math.min(TurnBackM, 0.35f * (b - a));
            float used = 0f;
            for (int i = 0; i < pairs; i++)
                foreach (int s in TurnAt(lane, far, sign, LaneAt(First(i)), LaneAt(Second(i)), used, back))
                {
                    used = m_TurnBack;
                    yield return s;
                }
            far -= sign * used;
            used = 0f;
            for (int i = 0; i < pairs; i++)
                foreach (int s in TurnAt(lane, near, -sign, LaneAt(Second(i)), LaneAt(First(i + 1 < pairs ? i + 1 : 0)), used, back))
                {
                    used = m_TurnBack;
                    yield return s;
                }
            near += sign * used;
            e = math.clamp(e, math.min(near, far), math.max(near, far));
            if (math.abs(e - stop.EntryM) > 1f)
                foreach (int s in AddRun(lane, stop.EntryM, e, 0f, math.sign(e - stop.EntryM) * RightM))
                    yield return s;
            for (int i = 0; i < pairs; i++)
            {
                foreach (int s in AddRun(lane, i == 0 ? e : near, far, LaneAt(First(i)), 0f))
                    yield return s;
                foreach (int s in AddRun(lane, far, near, LaneAt(Second(i)), 0f))
                    yield return s;
            }
            if (math.abs(e - near) > 12f)
                foreach (int s in AddRun(lane, near, e, LaneAt(First(0)), 0f))
                    yield return s;
            if (math.abs(e - stop.EntryM) > 1f)
                foreach (int s in AddRun(lane, e, stop.EntryM, 0f, math.sign(stop.EntryM - e) * RightM))
                    yield return s;
        }

        private float m_TurnBack;

        /// <summary>Where the machine turns from one lane to another: at the end of the stretch, or up to <paramref name="most"/> earlier
        /// (m_TurnBack), where the turn touches nothing.</summary>
        private IEnumerable<int> TurnAt(SnowcatLane lane, float at, float sign, float shareFrom, float shareTo, float first, float most)
        {
            float least = float.PositiveInfinity, best = first;
            for (float m = first; m <= most && least > 0f; m += PointM)
            {
                float s = at - sign * m;
                float3 pose = PoseIn(lane, s, sign, shareFrom, 0f);
                foreach (int k in m_Turn.Find(pose.xy, pose.z, InLane(lane, s, -sign, shareTo, 0f, 0f, TurnInM)))
                {
                    m_TurnBack = best;
                    yield return k;
                }
                if (m_Turn.TouchM < least)
                {
                    least = m_Turn.TouchM;
                    best = m;
                }
            }
            m_TurnBack = best;
            yield return 0;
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
