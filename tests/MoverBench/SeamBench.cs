// B-10: cabins that run through a mid station. The real loop builder, sampler and seam (LiftLoopCache, LiftLoopSeam, MidSeamRules) drive two
// gondolas front to front, straight and at an angle to the left and right. The hold poll here is ChairPinSystem's (SeamGate, PollHolds) without the census.
// The eye follows a cabin over the seam: its number changes loops there, so every cabin the eye follows must move on without a jump, at any
// speed of the game, while the lifts stop and start, alone or together, and while the loops are built again. No two cabins may come
// close to each other. At last the time of the two calls per pass.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Mathematics;
using Game.Pathfind;
using SkiResortMod.Systems;
using Unity.Entities;
using Unity.Mathematics;
using Random = System.Random;

namespace MoverBench
{
    internal static class SeamBench
    {
        private const float RopeUpM = 10f, GapM = 0.05f, FrontM = 16f, TopWheelM = 5.4f, BaseWheelM = 9.4f, AnchorM = 11.5f;
        private const int PollFrames = 16;

        private static Func<bool, string, string, bool> s_Check;

        private sealed class Site
        {
            public float3 Low, Top, Base, Summit, Axis, UpAxis;   // the way up of the lower and the upper gondola
            public float LowerM, UpperM;
            public MidBend Bend;
        }

        private static readonly MidBend[] s_Bends = { MidBend.Straight, MidBend.Left, MidBend.Right };

        private static Site MakeSite(Random rng, float lowerM, float upperM, MidBend bend = MidBend.Straight)
        {
            double heading = rng.NextDouble() * 2.0 * Math.PI;
            var s = new Site { Axis = new float3((float)Math.Cos(heading), 0f, (float)Math.Sin(heading)), LowerM = lowerM, UpperM = upperM };
            float rise = 0.2f + 0.3f * (float)rng.NextDouble();
            s.Low = new float3((float)(rng.NextDouble() * 6000.0 - 3000.0), 500f, (float)(rng.NextDouble() * 6000.0 - 3000.0));
            s.Top = s.Low + s.Axis * lowerM + new float3(0f, rise * lowerM, 0f);
            s.Bend = bend;
            s.UpAxis = s.Axis;
            s.Base = s.Top + s.Axis * (2f * FrontM + GapM);
            if (bend != MidBend.Straight)
            {
                MidStationRules.Pose bas = MidStationRules.MatePose(new MidStationRules.Pose { Position = s.Top, Rotation = quaternion.LookRotation(s.Axis, math.up()) },
                    SkiCatalog.StationByPrefab(SkiCatalog.Names.StationGondolaTop), SkiCatalog.StationByPrefab(SkiCatalog.Names.StationGondolaBase), bend);
                s.Base = bas.Position;
                s.UpAxis = math.mul(bas.Rotation, math.back());
            }
            s.Summit = s.Base + s.UpAxis * upperM + new float3(0f, rise * upperM, 0f);
            return s;
        }

        /// <summary>One line between two stations: both ropes in spans, the wheels where the stations have them.</summary>
        private static void Line(List<LiftLoopCache.CableLane> lanes, ref int id, float3 axis, float3 a, float3 b, Entity from, Entity to)
        {
            float3 side = 3f * new float3(axis.z, 0f, -axis.x);
            a += axis * AnchorM + new float3(0f, RopeUpM, 0f);
            b += -axis * AnchorM + new float3(0f, RopeUpM, 0f);
            int spans = Math.Max(1, (int)(math.distance(a, b) / 180f)), typeIndex = SkiCatalog.LiftById("gondola").Index;
            Entity last = from;
            for (int k = 0; k < spans; k++)
            {
                Entity next = k == spans - 1 ? to : new Entity { Index = id++, Version = 1 }, edge = new Entity { Index = id++, Version = 1 };
                float3 p = math.lerp(a, b, (float)k / spans), q = math.lerp(a, b, (float)(k + 1) / spans);
                for (int s = 0; s < 2; s++)
                {
                    float3 o = s == 0 ? side : -side, sag = new float3(0f, 4f, 0f);
                    var bez = new Bezier4x3(p + o, math.lerp(p, q, 1f / 3f) + o - sag, math.lerp(p, q, 2f / 3f) + o - sag, q + o);
                    lanes.Add(new LiftLoopCache.CableLane
                    {
                        m_Lane = new Entity { Index = id++, Version = 1 }, m_Owner = edge, m_Bezier = bez, m_Start = new PathNode(last, (ushort)s),
                        m_End = new PathNode(next, (ushort)s), m_Length = MathUtils.Length(bez), m_TypeIndex = typeIndex,
                    });
                }
                last = next;
            }
        }

        private static readonly Entity s_Low = new Entity { Index = 1, Version = 1 }, s_Top = new Entity { Index = 2, Version = 1 },
                                       s_Base = new Entity { Index = 3, Version = 1 }, s_Summit = new Entity { Index = 4, Version = 1 };

        private static void Build(Site site, int lowerCabins, int upperCabins, out LiftLoopCache.Loop lower, out LiftLoopCache.Loop upper)
        {
            int id = 100;
            var lanes = new List<LiftLoopCache.CableLane>();
            Line(lanes, ref id, site.Axis, site.Low, site.Top, s_Low, s_Top);
            Line(lanes, ref id, site.UpAxis, site.Base, site.Summit, s_Base, s_Summit);
            var stations = new List<Entity> { s_Low, s_Top, s_Base, s_Summit };
            var at = new List<float3> { site.Low, site.Top, site.Base, site.Summit };
            var up = new float3(0f, RopeUpM, 0f);
            var wheels = new List<float3> { site.Low - site.Axis * BaseWheelM + up, site.Top + site.Axis * TopWheelM + up,
                                            site.Base - site.UpAxis * BaseWheelM + up, site.Summit + site.UpAxis * TopWheelM + up };
            var byOwner = new Dictionary<int, int> { { 1, 0 }, { 2, 1 }, { 3, 2 }, { 4, 3 } };
            var roles = new List<sbyte> { (sbyte)StationRole.Base, (sbyte)StationRole.Top, (sbyte)StationRole.Base, (sbyte)StationRole.Top };
            var cache = new LiftLoopCache();
            cache.Build(lanes, stations, at, byOwner, wheels, roles);
            lower = cache.m_Loops.Find(l => l.m_BaseStation == s_Low);
            upper = cache.m_Loops.Find(l => l.m_BaseStation == s_Base);
            if (lower == null || upper == null)
                return;
            Fill(lower, lowerCabins, 1000);
            Fill(upper, upperCabins, 5000);
        }

        private static void Fill(LiftLoopCache.Loop loop, int cabins, int first)
        {
            loop.m_SpeedMps = loop.m_NominalMps = SkiCatalog.LiftById("gondola").SpeedMps;
            for (int i = 0; i < cabins; i++)
                loop.m_Chairs.Add(new Entity { Index = first + i, Version = 1 });
        }

        private static LiftLoopSeam Seam(Site site, LiftLoopCache.Loop lower, LiftLoopCache.Loop upper, out string why) =>
            LiftLoopSeam.Make(lower, upper, site.Top, FrontM, site.Base, FrontM, site.Bend, site.Axis, site.UpAxis, out why);

        private static void Grid(LiftLoopCache.Loop loop)
        {
            loop.m_Offsets.Clear();
            for (int i = 0; i < loop.m_Chairs.Count; i++)
                loop.m_Offsets.Add(i * loop.m_Length / loop.m_Chairs.Count);
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            var rng = new Random(395);
            Turns(rng);
            double longest = 0.0, worst = 0.0, nearest = double.MaxValue;
            int crossed = 0, opened = 0, closed = 0, inStop = 0;
            foreach (MidBend bend in s_Bends)
            foreach (int speed in new[] { 1, 2, 4, 8 })
                foreach (double fps in new[] { 60.0, 24.0 })
                {
                    var run = new Drive(rng, speed, fps, bend);
                    run.Go();
                    longest = Math.Max(longest, run.LongestSyncS);
                    worst = Math.Max(worst, run.WorstJumpM);
                    nearest = Math.Min(nearest, run.NearestM);
                    crossed += run.Crossed;
                    opened += run.Opened;
                    closed += run.Closed;
                    inStop += run.StopCrossed;
                }
            check(crossed > 500 && opened > 20 && closed > 20, "bench/B-10", $"too little happened: {crossed} crossings, opened {opened}, closed {closed}");
            Console.WriteLine($"INFO  bench/B-10: {crossed} cabins crossed the seam, {opened} times opened and {closed} times closed, {inStop} cabins crossed in the frame of a stop; no cabin moved more than " +
                              $"{worst:F3} m past its own speed, none came nearer to another than {nearest:F1} m, {longest:F0} s to get in step at most");
            Cost(rng);
        }

        /// <summary>Both forms of the turn: the same places outside it, one length, and no jump where they part.</summary>
        private static void Turns(Random rng)
        {
            double worst = 0.0, slowest = 1.0, sharpest = 0.0, fromFront = 0.0;
            for (int round = 0; round < 60; round++)
            {
                Site site = MakeSite(rng, 700f + 1500f * (float)rng.NextDouble(), 700f + 1500f * (float)rng.NextDouble(), s_Bends[round % 3]);
                Build(site, 30, 30, out LiftLoopCache.Loop lower, out LiftLoopCache.Loop upper);
                if (!s_Check(lower != null && upper != null, "bench/B-10", "the two lines did not close"))
                    return;
                Build(site, 30, 30, out LiftLoopCache.Loop plainLower, out LiftLoopCache.Loop plainUpper);
                Fill(lower, Math.Max(0, (int)(lower.m_Length / 50.0) - 30), 2000);
                Fill(upper, Math.Max(0, (int)(upper.m_Length / 50.0) - 30), 6000);
                LiftLoopSeam seam = Seam(site, lower, upper, out string why);
                if (!s_Check(seam != null, "bench/B-10", "no seam: " + why))
                    return;
                foreach ((LiftLoopCache.Loop loop, LiftLoopCache.Loop plain, bool isLower) in new[] { (lower, plainLower, true), (upper, plainUpper, false) })
                {
                    LiftLoopCache.SeamTurn turn = loop.m_Seam;
                    s_Check(Math.Abs(turn.PlainLength - plain.m_Length) < 1e-6, "bench/B-10", "the plain length is another one");
                    float3 last = default;
                    for (int form = 0; form < 2; form++)
                    {
                        LiftLoopCache.SetTurn(loop, turn, form == 1);
                        s_Check(loop.m_Length == turn.Length, "bench/B-10", "the forms have two lengths");
                        const double Step = 0.25;
                        for (double s = 0.0; s < loop.m_Length; s += Step)
                        {
                            LiftLoopCache.Sample(loop, s, out float3 at, out _);
                            bool inTurn = s > turn.ArcS && s < turn.ArcS + turn.ArcM;
                            if (!inTurn)
                            {
                                LiftLoopCache.Sample(plain, LiftLoopCache.ToPlain(turn, s), out float3 was, out _);
                                worst = Math.Max(worst, math.distance(at, was));
                            }
                            else if (form == 0 && s - Step > turn.ArcS)
                            {
                                slowest = Math.Min(slowest, math.distance(at, last) / Step);
                            }
                            double back = LiftLoopCache.FromPlain(turn, LiftLoopCache.ToPlain(turn, s));
                            if (Math.Abs(back - s) > 1e-6)
                                s_Check(false, "bench/B-10", $"place {s:F2} m comes back as {back:F2} m");
                            // no jump along the way but the one at the seam
                            bool seamHere = form == 1 && s - Step < turn.SeamS && s >= turn.SeamS;
                            if (s > 0.0 && !seamHere && math.distance(at, last) > 1.12 * Step + 0.02)
                                s_Check(false, "bench/B-10", $"form {form}: a jump of {math.distance(at, last):F2} m at {s:F1} of {loop.m_Length:F1} m");
                            last = at;
                        }
                    }
                    LiftLoopCache.SetTurn(loop, turn, true);
                    LiftLoopCache.Sample(loop, turn.SeamS - 1e-4, out float3 comes, out _);
                    LiftLoopCache.Sample(loop, turn.SeamS + 1e-4, out float3 goes, out _);
                    s_Check(math.distance(comes, isLower ? seam.Up : seam.Down) < 0.05f && math.distance(goes, isLower ? seam.Down : seam.Up) < 0.05f, "bench/B-10",
                            "a cabin does not jump from one lane of the seam to the other");
                }
                // both ways over the seam: the same place and the same heading on both loops, and never a sharp corner on the way
                foreach ((LiftLoopCache.Loop from, LiftLoopCache.Loop to) in new[] { (lower, upper), (upper, lower) })
                {
                    float3 before = default;
                    for (double d = -30.0; d <= 30.0; d += 0.5)
                    {
                        LiftLoopCache.Loop on = d < 0.0 ? from : to;
                        LiftLoopCache.Sample(on, on.m_Seam.SeamS + (d == 0.0 ? 1e-3 : d), out float3 at, out float3 way);
                        way = math.normalize(new float3(way.x, 0f, way.z));
                        if (d > -30.0)
                            sharpest = Math.Max(sharpest, math.degrees(Math.Acos(Math.Min(1f, math.dot(way, before)))));
                        before = way;
                        if (site.Bend != MidBend.Straight && Math.Abs(d) < 7.0)
                        {
                            float3 mid = MidStationRules.BendPose(new MidStationRules.Pose { Position = site.Top, Rotation = quaternion.LookRotation(site.Axis, math.up()) },
                                SkiCatalog.StationByPrefab(SkiCatalog.Names.StationGondolaTop), site.Bend).Position;
                            fromFront = Math.Max(fromFront, math.distance(at.xz, mid.xz));
                        }
                    }
                }
            }
            s_Check(worst < 0.02, "bench/B-10", $"the turn at a mid station moves a cabin outside of it by {worst:F3} m");
            s_Check(sharpest < 4.5, "bench/B-10", $"a cabin turns by {sharpest:F1} degrees within half a meter at the seam");
            s_Check(fromFront < 9.0, "bench/B-10", $"a cabin passes the seam {fromFront:F1} m from the piece between the halves");
            s_Check(slowest > 0.05, "bench/B-10", $"a cabin nearly stands behind the wheel ({slowest:P0} of its speed)");
            Console.WriteLine($"INFO  bench/B-10: outside the turn no cabin moves more than {worst * 1000.0:F1} mm, behind the wheel it keeps {slowest:P0} of its speed at least, over the seam it turns {sharpest:F1} degrees in half a meter at most");
        }

        private sealed class Hold
        {
            public bool Held, Want;
            public double Frozen;
        }

        /// <summary>Half an hour of the game with stops, starts and builds in between.</summary>
        private sealed class Drive
        {
            public double LongestSyncS, WorstJumpM, NearestM = double.MaxValue;
            public int Crossed, Opened, Closed, StopCrossed;

            private readonly Random m_Rng;
            private readonly int m_Speed;
            private readonly double m_Fps;
            private Site m_Site;
            private LiftLoopCache.Loop m_Lower, m_Upper;
            private LiftLoopSeam m_Seam;
            private readonly Hold m_LowerHold = new Hold(), m_UpperHold = new Hold();
            private readonly List<(int Lower, int Upper)> m_Pairs = new List<(int, int)>();
            private int[] m_LowerEye, m_UpperEye;   // which cabin of the eye sits here
            private float3[] m_Seen;

            private readonly MidBend m_Bend;

            public Drive(Random rng, int speed, double fps, MidBend bend)
            {
                m_Bend = bend;
                m_Rng = rng;
                m_Speed = speed;
                m_Fps = fps;
            }

            private double Clock(Hold h, double t) => h.Held ? h.Frozen : t;

            public void Go()
            {
                m_Site = MakeSite(m_Rng, 900f + 900f * (float)m_Rng.NextDouble(), 900f + 900f * (float)m_Rng.NextDouble(), m_Bend);
                Build(m_Site, 1, 1, out LiftLoopCache.Loop a, out LiftLoopCache.Loop b);
                int n1 = (int)(a.m_Length / (47.0 + 6.0 * m_Rng.NextDouble())), n2 = (int)(b.m_Length / (50.0 + 6.0 * m_Rng.NextDouble()));
                Build(m_Site, n1, n2, out m_Lower, out m_Upper);
                m_Seam = Seam(m_Site, m_Lower, m_Upper, out string why);
                if (!s_Check(m_Seam != null, "bench/B-10", "no seam in the drive: " + why))
                    return;
                Grid(m_Lower);
                Grid(m_Upper);
                m_LowerEye = new int[n1];
                m_UpperEye = new int[n2];
                m_Seen = new float3[n1 + n2];
                for (int i = 0; i < n1; i++) m_LowerEye[i] = i;
                for (int i = 0; i < n2; i++) m_UpperEye[i] = n1 + i;
                double t = 1.0e6 + 1000.0 * m_Rng.NextDouble(), end = t + 1800.0 * Math.Sqrt(m_Speed), dt = m_Speed / m_Fps, nextEvent = t + 200.0;
                m_Seam.Start(t, t);
                s_Check(Math.Abs(m_Seam.BehindM(t, t)) < 1e-6 && m_Seam.State == SeamState.Open, "bench/B-10", "a pair does not start in step");
                Look(t, first: true, dt);
                bool pollNow = true;
                int frame = 0;
                double syncFrom = -1.0, limit = 1.12 * SkiCatalog.LiftById("gondola").SpeedMps * (1.0 + MidSeamRules.MaxSpeedChange) * dt;
                while (t < end)
                {
                    t += dt * (0.7 + 0.6 * m_Rng.NextDouble());
                    frame++;
                    if (t > nextEvent)
                    {
                        nextEvent = t + 20.0 + 160.0 * m_Rng.NextDouble();
                        switch (m_Rng.Next(6))
                        {
                            case 0: m_LowerHold.Want = !m_LowerHold.Want; break;
                            case 1: m_UpperHold.Want = !m_UpperHold.Want; break;
                            case 2: m_LowerHold.Want = m_UpperHold.Want = true; break;
                            case 3: m_LowerHold.Want = m_UpperHold.Want = false; break;
                            case 4: Rebuild(t); break;
                            default: m_LowerHold.Want = m_UpperHold.Want = false; nextEvent += 200.0; break;
                        }
                    }
                    if (pollNow || frame % PollFrames == 0)
                    {
                        pollNow = false;
                        pollNow = Poll(t);
                    }
                    bool wasOpen = m_Seam.State == SeamState.Open;
                    if (m_Seam.Step(dt, m_LowerHold.Held, m_UpperHold.Held, Clock(m_LowerHold, t), Clock(m_UpperHold, t)))
                    {
                        if (wasOpen) { Closed++; pollNow = true; }
                        else Opened++;
                    }
                    if (m_Seam.State != SeamState.Syncing)
                        syncFrom = -1.0;
                    else if (syncFrom < 0.0)
                        syncFrom = t;
                    else
                        LongestSyncS = Math.Max(LongestSyncS, t - syncFrom);
                    if (m_Seam.State == SeamState.Open && m_LowerHold.Held == m_UpperHold.Held)
                    {
                        m_Seam.Crossings(Clock(m_LowerHold, t), Clock(m_UpperHold, t), m_Pairs);
                        StopCrossed += m_LowerHold.Held ? m_Pairs.Count : 0;
                        foreach ((int i, int k) in m_Pairs)
                        {
                            Crossed++;
                            if (m_Seam.AheadM(true, i, t) > 0.0 || m_Seam.SinceM(false, k, t) > 1.3 * limit)
                                s_Check(false, "bench/B-10", $"a cabin that crossed is {m_Seam.SinceM(false, k, t):F2} m behind the seam, the other one {m_Seam.AheadM(true, i, t):F2} m before it");
                            (m_LowerEye[i], m_UpperEye[k]) = (m_UpperEye[k], m_LowerEye[i]);
                        }
                    }
                    Look(t, first: false, 1.3 * limit);
                }
            }

            private bool Poll(double t)
            {
                m_Seam.BeforePoll(m_LowerHold.Held, m_UpperHold.Held);
                One(m_LowerHold, m_Lower, t);
                One(m_UpperHold, m_Upper, t);
                return m_Seam.AfterPoll(m_LowerHold.Held, m_UpperHold.Held);
            }

            private void One(Hold h, LiftLoopCache.Loop loop, double t)
            {
                bool stands = m_Seam.Stops(loop == m_Lower, h.Want);
                if (stands && !h.Held)
                {
                    h.Held = true;
                    h.Frozen = t;
                }
                else if (!stands && h.Held)
                {
                    for (int i = 0; i < loop.m_Offsets.Count; i++)
                        loop.m_Offsets[i] = LiftLoopHold.Rebase(loop.m_Offsets[i], loop.m_SpeedMps, h.Frozen, t, loop.m_Length);
                    h.Held = false;
                }
            }

            /// <summary>The same lifts built again, the cabins in another order: every cabin stays where it is.</summary>
            private void Rebuild(double t)
            {
                Build(m_Site, m_Lower.m_Chairs.Count, m_Upper.m_Chairs.Count, out LiftLoopCache.Loop lower, out LiftLoopCache.Loop upper);
                LiftLoopSeam seam = Seam(m_Site, lower, upper, out _);
                Carry(m_Lower, lower, Clock(m_LowerHold, t), ref m_LowerEye);
                Carry(m_Upper, upper, Clock(m_UpperHold, t), ref m_UpperEye);
                seam.Continue(m_Seam);
                if (m_Seam.State == SeamState.Open)
                    s_Check(seam.State == SeamState.Open, "bench/B-10", "a build closes the seam");
                m_Lower = lower;
                m_Upper = upper;
                m_Seam = seam;
            }

            private static void Carry(LiftLoopCache.Loop old, LiftLoopCache.Loop loop, double clock, ref int[] eye)
            {
                loop.m_Chairs.Reverse();
                var next = new int[eye.Length];
                for (int i = 0; i < loop.m_Chairs.Count; i++)
                {
                    int was = old.m_Chairs.IndexOf(loop.m_Chairs[i]);
                    loop.m_Offsets.Add(LiftLoopSeam.Carried(old.m_Offsets[was], old, loop, clock, clock));
                    next[i] = eye[was];
                }
                eye = next;
            }

            private void Look(double t, bool first, double limit)
            {
                var now = new float3[m_Seen.Length];
                Place(m_Lower, m_LowerEye, Clock(m_LowerHold, t), now);
                Place(m_Upper, m_UpperEye, Clock(m_UpperHold, t), now);
                for (int i = 0; !first && i < now.Length; i++)
                {
                    double over = math.distance(now[i], m_Seen[i]) - limit;
                    WorstJumpM = Math.Max(WorstJumpM, over);
                    if (over > 0.05)
                        s_Check(false, "bench/B-10", $"speed {m_Speed}, {m_Fps} fps, {m_Seam.State}: a cabin jumps {math.distance(now[i], m_Seen[i]):F2} m (at most {limit:F2} m)");
                }
                m_Seen = now;
                float3 mid = 0.5f * (m_Site.Top + m_Site.Base) + new float3(0f, RopeUpM, 0f);
                for (int i = 0; i < now.Length; i++)
                    for (int k = i + 1; k < now.Length && math.distance(now[i], mid) < 60f; k++)
                    {
                        double d = math.distance(now[i], now[k]);
                        NearestM = Math.Min(NearestM, d);
                        if (d < 4.0)
                            s_Check(false, "bench/B-10", $"speed {m_Speed}, {m_Seam.State}: two cabins {d:F1} m apart");
                    }
            }

            private static void Place(LiftLoopCache.Loop loop, int[] eye, double clock, float3[] into)
            {
                for (int i = 0; i < loop.m_Offsets.Count; i++)
                {
                    LiftLoopCache.Sample(loop, LiftLoopSeam.PlaceOf(loop, i, clock), out float3 at, out _);
                    into[eye[i]] = at;
                }
            }
        }

        /// <summary>What a mid station costs per frame on top of its cabins, and once per crossing.</summary>
        private static void Cost(Random rng)
        {
            Site site = MakeSite(rng, 2500f, 2500f, MidBend.Left);
            Build(site, 100, 100, out LiftLoopCache.Loop lower, out LiftLoopCache.Loop upper);
            LiftLoopSeam seam = Seam(site, lower, upper, out _);
            Grid(lower);
            Grid(upper);
            seam.Start(1000.0, 1000.0);
            var pairs = new List<(int, int)>();
            double t = 1000.0;
            const int Passes = 200000;
            long before = 0, bytes = 0;
            var watch = new Stopwatch();
            for (int k = 0; k < 2 * Passes; k++)
            {
                if (k == Passes)
                {
                    before = GC.GetAllocatedBytesForCurrentThread();
                    watch.Start();
                }
                t += 1.0 / 60.0;
                seam.Step(1.0 / 60.0, false, false, t, t);
                seam.Crossings(t, t, pairs);
            }
            watch.Stop();
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            double us = watch.Elapsed.TotalMilliseconds * 1000.0 / Passes;
            Console.WriteLine($"BENCH bench/B-10: {us:F3} us per frame for a mid station with 200 cabins, {bytes} bytes for {Passes} frames");
            s_Check(us < 5.0 && bytes < 10000, "bench/B-10", $"the seam costs {us:F2} us and {bytes} bytes");
        }
    }
}
