// The snowcats of the grooming sheds: one prop per bought groomer, parked on the apron at its bay with a lit lamp above, and out on the
// trails of its ski area at night (SnowcatNight draws the drives, this file shows them). While the limits rest (an older city's grace)
// they only stand there. Trails without a way over the snow keep the machine of SkiGroomerSystem.cs, which appears on them.
// The night is made ahead of its window, spread over frames: what stands there tile by tile (SkiGroomerSystem.Things.cs), then the drives.
// After a load in the night nothing shows before that is done, so no snowcat jumps from its bay to its place.
// Nothing is saved: a drive is a function of the city and the clock. Logs: [sheds] per change, [night] per ski area and night.
// Engine notes: EngineNotes/SnowcatNight.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Colossal.Mathematics;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiGroomerSystem
    {
        /// <summary>The bay lamp: a vanilla prop (its light follows the game's Night flag). Without it the bays stay unlit.</summary>
        private const string LampPrefabName = "WallLight03";

        private const int ShedPollPasses = 32;
        private const double StepBudgetMs = 0.35;

        /// <summary>Passes to wait after a load for the night skiing (SkiDaySystem.TryNightRunKnown) and for the first snow of the trails.</summary>
        private const int KnownWaitPasses = 1200;

        /// <summary>A city without a shed for this many passes after a load has none: one that comes now is new.</summary>
        private const int EmptyWaitPasses = 300;

        /// <summary>The first machine waits at most this long, once its drives are made, for a patrol sweep that is still out or a guest who
        /// still skis (s of the render clock).</summary>
        private const double SweepHoldS = 90.0;

        /// <summary>The edge of one obstacle search, and how far around the trails the machines may drive (m).</summary>
        private const float TileM = 512f, AroundM = 90f;

        /// <summary>A parked machine follows the ground again after this many passes (a terrain edit on the apron).</summary>
        private const int ParkedPasses = 900;

        /// <summary>One bought groomer and its bay.</summary>
        private sealed class Cat
        {
            public SkiOperationsSystem.ShedAnswer Shed;
            public int Bay;
            public float2 Home;
            public float HomeYaw;
            public Entity Prop, Lamp;
            public GroomerGround Ground;
            public float3 LastPosition;
            public double LastWriteS;
            public int SinceWrite;
            public bool WriteNow, WasOut;
            public ShedNight Night;      // tonight's drive, null = it stays in its bay
            public SnowcatDrive Drive;
        }

        private enum NightStage : byte { Hour, Snow, Things, Drives, Done }

        /// <summary>One ski area's night.</summary>
        private sealed class ShedNight
        {
            public Entity Gate;
            public NightStage Stage;
            public bool FromLoad;        // made in the middle of its window: the machines appear where they belong
            public bool GuestsWait;      // its drives are not made yet: guests still ski (GuestWaitHours)
            public int Waited;
            public double AnchorS;       // the render clock at the window's begin
            public double HeldS;
            public bool Out;
            public SnowcatNightInput Input;
            public SkiOperationsSystem.NightTours Tours;
            public readonly List<int2> Tiles = new List<int2>();
            public readonly List<float3> Marks = new List<float3>();     // where the machines may drive (x, z, radius)
            public bool BuildingsRead;                                   // of the last tile
            public readonly HashSet<Entity> Seen = new HashSet<Entity>();
            public SnowcatNight Night;
            public IEnumerator<int> Steps;
            public double Ms, MostMs;
            public int Frames;
        }

        private SkiCarrierSystem m_Carrier;
        private SkiDaySystem m_SkiDay;
        private SkiDaylightSystem m_Daylight;
        private TimeSystem m_Time;
        private readonly List<SkiOperationsSystem.ShedAnswer> m_Sheds = new List<SkiOperationsSystem.ShedAnswer>();
        private readonly List<Cat> m_Cats = new List<Cat>();
        private readonly List<ShedNight> m_Nights = new List<ShedNight>();
        private readonly HashSet<Entity> m_DrivenTonight = new HashSet<Entity>();    // a snowcat of a shed comes by: a cat track needs no other
        private readonly HashSet<Entity> m_AppearTonight = new HashSet<Entity>();    // tonight's tour has no snow route to it
        private Entity m_LampPrefab;
        private EntityArchetype m_LampArchetype, m_LampLive;
        private int m_ShedVersion, m_ShedPoll, m_EmptyPasses;
        private bool m_NightsMade;       // tonight's list of ski areas stands
        private bool m_ShedsShown;       // the first look after a load is over: the snowcats may be seen
        private bool m_LampNight, m_HaveLampNight;
        private int m_LampPasses;
        private double m_NextLampS;
        private int m_CatsShown;

        private void CreateSheds()
        {
            m_Carrier = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_SkiDay = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
        }

        private void ForgetSheds()
        {
            m_Cats.Clear();
            m_Nights.Clear();
            m_Sheds.Clear();
            m_DrivenTonight.Clear();
            m_AppearTonight.Clear();
            m_ShedVersion = -1;
            m_ShedPoll = m_EmptyPasses = 0;
            m_NightsMade = m_ShedsShown = m_HaveLampNight = false;
            m_LampPasses = 0;
            m_CatsShown = 0;
            m_LampPrefab = Entity.Null;
            ForgetThings();
        }

        private void ResolveLamp()
        {
            m_LampPrefab = FindPrefab(LampPrefabName);
            if (m_LampPrefab == Entity.Null)
            {
                Mod.Log.Warn($"Groomers: the prop {LampPrefabName} is not loaded; the bays of the grooming sheds have no lamp");
                return;
            }
            m_LampArchetype = EntityManager.GetComponentData<ObjectData>(m_LampPrefab).m_Archetype;
            m_LampLive = PrefabLookup.LivePropArchetype(EntityManager, m_LampArchetype);
        }

        /// <summary>The sheds, tonight's drives, the props. Before the tracks: tonight's drives decide which of them get a machine.</summary>
        private void ShedPass(double timeS)
        {
            if (--m_ShedPoll <= 0)
            {
                m_ShedPoll = ShedPollPasses;
                int version = m_Operations.Sheds(m_Sheds);
                if (version != m_ShedVersion)
                {
                    m_ShedVersion = version;
                    SyncCats();
                }
            }
            if (m_Cats.Count == 0 && m_Nights.Count == 0)
            {
                if (m_ShedsShown || ++m_EmptyPasses > EmptyWaitPasses)
                {
                    m_ShedsShown = true;
                    m_NightsMade = SnowcatWindow.Evening(SinceNoon(), m_Daylight.DayClose);   // a shed placed in the night starts with the next one
                }
                return;
            }
            Nights(timeS);
            SpawnOneCat(timeS);
            RefreshLamps(timeS);
        }

        private double SinceNoon() => SnowcatWindow.SinceNoon(SkiDayRules.HourOf(m_Time.normalizedTime));

        /// <summary>One Cat per bought groomer. A shed that moved gets new ones, and they stay in until the next night.</summary>
        private void SyncCats()
        {
            int was = m_Cats.Count;
            for (int i = m_Cats.Count - 1; i >= 0; i--)
            {
                Cat c = m_Cats[i];
                bool stands = false;
                foreach (SkiOperationsSystem.ShedAnswer s in m_Sheds)
                    if (s.Building == c.Shed.Building && c.Bay < s.Groomers && s.At.Equals(c.Shed.At))
                    {
                        stands = true;
                        c.Shed = s;      // its ski area may have changed
                    }
                if (stands)
                    continue;
                RemoveCat(c);
                m_Cats.RemoveAt(i);
            }
            foreach (SkiOperationsSystem.ShedAnswer s in m_Sheds)
            {
                float3 nose = math.mul(s.At.m_Rotation, new float3(0f, 0f, 1f));
                var shed = new SnowcatShed { Origin = s.At.m_Position.xz, YawRad = math.atan2(nose.x, nose.z) };
                for (int bay = 0; bay < math.min(s.Groomers, SnowcatBays.Count); bay++)
                    if (!m_Cats.Exists(c => c.Shed.Building == s.Building && c.Bay == bay))
                        m_Cats.Add(new Cat { Shed = s, Bay = bay, Home = SnowcatBays.CatAt(shed, bay), HomeYaw = shed.YawRad });
            }
            if (was != m_Cats.Count)
                Mod.Log.Info($"Groomers [sheds]: {m_Sheds.Count} grooming shed(s) with {m_Cats.Count} snowcat(s)");
        }

        private void RemoveCat(Cat c)
        {
            RemoveEntity(ref c.Prop);
            RemoveEntity(ref c.Lamp);
            c.Ground = default;
        }

        private void RemoveEntity(ref Entity e)
        {
            if (e == Entity.Null)
                return;
            if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e))
                EntityManager.AddComponent<Deleted>(e);   // perf-sync-ok: a shed went or moved
            e = Entity.Null;
        }

        private void RemoveAllCats()
        {
            foreach (Cat c in m_Cats)
                RemoveCat(c);
        }

        // ---- tonight's drives ---------------------------------------------------------------------------------------------------------

        private void Nights(double timeS)
        {
            double x = SinceNoon();
            if (!SnowcatWindow.Evening(x, m_Daylight.DayClose))
            {
                foreach (Cat c in m_Cats)
                    if (PlaceOf(c, timeS, out _))
                        return;   // a late one drives home first
                if (m_Nights.Count > 0)
                    EndNights();
                m_NightsMade = false;
                m_ShedsShown = true;
                return;
            }
            if (!m_NightsMade)
            {
                bool force = m_Operations.InForce;
                if (force && !m_Operations.Rated)
                    return;   // just loaded: the plan waits for the trails' ratings
                m_NightsMade = true;
                foreach (Cat c in m_Cats)
                    if (force && !m_Nights.Exists(n => n.Gate == c.Shed.Gate))
                        m_Nights.Add(new ShedNight { Gate = c.Shed.Gate, FromLoad = !m_ShedsShown });
            }
            bool all = true, busy = false;
            foreach (ShedNight n in m_Nights)
            {
                if (n.Stage != NightStage.Done)
                {
                    if (!busy)           // one night at a time: the budget is per frame
                        Work(n, x, timeS);
                    busy |= n.Stage != NightStage.Hour;
                    all &= n.Stage == NightStage.Done || !n.FromLoad;
                }
                else if (!n.Out && n.Night != null && timeS >= n.AnchorS)
                {
                    // the sweep and the last guests ski down first
                    double held = timeS - n.AnchorS;
                    if (!n.FromLoad && n.HeldS + held < SweepHoldS && (m_Dark.SweepOutNow || GuestSkiing(n.Gate)))
                    {
                        n.HeldS += held;
                        n.AnchorS = timeS;
                    }
                    else
                        n.Out = true;
                }
            }
            m_ShedsShown |= all;
        }

        /// <summary>A shed's drives for tonight are being made, or wait for the last guests.</summary>
        private bool DrivesPending()
        {
            foreach (ShedNight n in m_Nights)
                if (!n.FromLoad && n.Stage != NightStage.Done && (n.GuestsWait || n.Stage != NightStage.Hour))
                    return true;
            return false;
        }

        private void EndNights()
        {
            m_Nights.Clear();
            foreach (Cat c in m_Cats)
            {
                c.WriteNow |= c.Drive != null;
                c.Night = null;
                c.Drive = null;
            }
            if (m_DrivenTonight.Count + m_AppearTonight.Count > 0)
                m_SyncedOperations = -1;   // the cat tracks may have their own machine again
            m_DrivenTonight.Clear();
            m_AppearTonight.Clear();
        }

        private void Work(ShedNight n, double x, double timeS)
        {
            long t0 = Stopwatch.GetTimestamp();
            switch (n.Stage)
            {
                case NightStage.Hour:
                    Begin(n, x, timeS);
                    break;
                case NightStage.Snow:
                    if (!SnowKnown(n) && !Waited(n, timeS))
                        break;
                    n.Stage = NightStage.Done;   // summer: nobody drives
                    if (!ReadSnow(n))
                        break;
                    TilesOf(n);
                    MarksOf(n);
                    n.Stage = NightStage.Things;
                    break;
                case NightStage.Things:
                    if (!OwnReady(timeS, t0))
                        break;
                    if (n.Tiles.Count > 0)
                    {
                        int2 tile = n.Tiles[n.Tiles.Count - 1];
                        if (!n.BuildingsRead)
                            m_Carrier.StandingBoxes(new Bounds2((float2)tile * TileM, (float2)tile * TileM + TileM), n.Seen, n.Input.Boxes);
                        else
                        {
                            ReadTile(tile, n.Marks, n.Input.Boxes);
                            n.Tiles.RemoveAt(n.Tiles.Count - 1);
                        }
                        n.BuildingsRead = !n.BuildingsRead;
                        break;
                    }
                    n.Input.Boxes.AddRange(m_OwnBoxes);
                    n.Input.Pipes.AddRange(m_OwnPipes);
                    n.Night = new SnowcatNight(n.Input);
                    n.Steps = n.Night.Steps().GetEnumerator();
                    n.Stage = NightStage.Drives;
                    break;
                case NightStage.Drives:
                    bool more = true;
                    while (more && SkiFrameCost.Ms(t0) < StepBudgetMs)
                        more = n.Steps.MoveNext();
                    if (!more)
                        Finish(n, timeS);
                    break;
            }
            double ms = SkiFrameCost.Ms(t0);
            n.Ms += ms;
            n.MostMs = Math.Max(n.MostMs, ms);
            n.Frames++;
            if (n.Stage == NightStage.Done && n.Night != null)
                LogNight(n);
        }

        /// <summary>The wait is over. Only a running clock counts: nothing becomes known in a paused city.</summary>
        private bool Waited(ShedNight n, double timeS)
        {
            if (timeS != m_LastTimeS)
                n.Waited++;
            return n.Waited > KnownWaitPasses;
        }

        /// <summary>The window's begin is known (the lifts' closing, with or without night skiing) and near: the plan is read.</summary>
        private void Begin(ShedNight n, double x, double timeS)
        {
            bool open = false;
            if (n.Gate != Entity.Null && m_SkiDay.IsArmed && !m_SkiDay.TryNightRunKnown(n.Gate, out open) && !Waited(n, timeS))
                return;
            double start = SnowcatWindow.StartOf(open, m_Daylight.DayClose);
            if (x < start - SnowcatWindow.LeadHours)
            {
                n.FromLoad = false;      // still parked
                return;
            }
            n.GuestsWait = SnowcatWindow.MayWait(x, open, m_Daylight.DayClose) && GuestSkiing(n.Gate);
            if (n.GuestsWait)
            {
                n.FromLoad = false;      // parked: they leave after the last guest, on drives that still end in time
                return;
            }
            if (!n.FromLoad)
                start = Math.Max(start, x);   // late (guests still skied, or the area gave up its night skiing): they leave now, not in the middle
            n.Waited = 0;
            n.AnchorS = timeS - (x - start) * SnowcatWindow.HourS;
            n.Input = new SnowcatNightInput { Boxes = new List<SnowcatBox>(), Pipes = new List<SnowcatPipe>(), Lifts = new List<GroomerCenterline.LiftPiece>(m_LiftPieces), WindowS = SnowcatWindow.LengthS(start) };
            n.Stage = m_Operations.TryNightInput(n.Gate, n.Input, out n.Tours) ? NightStage.Snow : NightStage.Done;
        }

        private bool SnowKnown(ShedNight n)
        {
            foreach (GroomTour tour in n.Input.Tours)
                foreach (GroomStop stop in tour.Stops)
                    if (TrySnow(n.Tours.Trails[stop.Trail], out RunSnow snow) && snow.Source == RunSnowSource.Estimated)
                        return false;
            return true;
        }

        private bool TrySnow(Entity trail, out RunSnow snow)
        {
            snow = default;
            if (!m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row))
                return false;
            snow = m_Injection.GetRunSnow(trail, (RunKind)row.Kind, row.NodeBottomM, row.NodeTopM);
            return true;
        }

        /// <summary>Which trails have snow to groom, read once for the night. False: none.</summary>
        private bool ReadSnow(ShedNight n)
        {
            var works = new HashSet<int>();
            foreach (GroomTour tour in n.Input.Tours)
                foreach (GroomStop stop in tour.Stops)
                    if (TrySnow(n.Tours.Trails[stop.Trail], out RunSnow snow) && snow.Share >= GroomerRules.CloseBelowShare)
                        works.Add(stop.Trail);
            n.Input.Works = works.Contains;
            return works.Count > 0;
        }

        /// <summary>The squares around the trails and sheds that hold everything a machine could meet.</summary>
        private static void TilesOf(ShedNight n)
        {
            var tiles = new HashSet<int2>();
            void Near(float2 p, float r)
            {
                int2 lo = (int2)math.floor((p - r) / TileM), hi = (int2)math.floor((p + r) / TileM);
                for (int i = lo.x; i <= hi.x; i++)
                    for (int j = lo.y; j <= hi.y; j++)
                        tiles.Add(new int2(i, j));
            }
            foreach (GroomTrail t in n.Input.Net.Trails)
                for (int i = 0; i < t.Shape.Count; i++)
                {
                    float2 a = t.Shape.Pos[i], b = t.Shape.Pos[math.min(i + 1, t.Shape.Count - 1)];
                    int m = math.max(1, (int)math.ceil(math.distance(a, b) / 100f));
                    for (int k = 0; k < m; k++)
                        Near(math.lerp(a, b, (float)k / m), 0.5f * t.Shape.Width[i] + AroundM);
                }
            foreach (SnowcatShed s in n.Input.Sheds)
                Near(s.Origin, GroomCapacityRules.ShedLinkM + AroundM);
            n.Tiles.AddRange(tiles);
            foreach (Entity shed in n.Tours.Sheds)
                n.Seen.Add(shed);        // SnowcatBays.Zone stands for it
        }

        private void Finish(ShedNight n, double timeS)
        {
            n.Stage = NightStage.Done;
            n.Steps = null;
            if (!n.FromLoad)
                n.AnchorS = Math.Max(n.AnchorS, timeS);
            foreach (Cat c in m_Cats)
            {
                int shed = n.Tours.Sheds.IndexOf(c.Shed.Building);
                SnowcatDrive drive = shed < 0 ? null : n.Night.Drives.Find(d => d.Shed == shed && d.Bay == c.Bay);
                if (drive?.Route == null)
                    continue;
                c.Night = n;
                c.Drive = drive;
            }
            foreach (int t in n.Night.Trails)
                m_DrivenTonight.Add(n.Tours.Trails[t]);
            foreach (GroomTour tour in n.Input.Tours)
                foreach (GroomStop stop in tour.Stops)
                    if (stop.NoRoute)
                        m_AppearTonight.Add(n.Tours.Trails[stop.Trail]);
            m_SyncedOperations = -1;     // SyncWithCatalog reads the two sets
        }

        private void LogNight(ShedNight n)
        {
            int drives = 0, stops = 0, dropped = 0, meets = 0;
            float slow = float.MaxValue, fast = 0f, last = 0f, km = 0f, touch = 0f;
            foreach (SnowcatDrive d in n.Night.Drives)
            {
                dropped += d.Dropped;
                if (d.Route == null)
                    continue;
                drives++;
                stops += d.Stops;
                meets += d.MeetS > 0f ? 1 : 0;
                slow = math.min(slow, d.Route.CruiseMps);
                fast = math.max(fast, d.Route.CruiseMps);
                last = math.max(last, d.EndS);
                km += d.Route.LengthM / 1000f;
                touch += d.TouchM;
            }
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "Groomers [night]: ski area {0}: {1} of {2} snowcat(s) out to {3} trail stop(s), {4:0.0} km at {5:0.0} to {6:0.0} m/s, the last one home after {7:0.0} of {8:0.0} h{9}; " +
                "{10} left out for time, {11} meeting(s) left; {12} thing(s) and {16} halfpipe(s) kept clear of, {17} trail(s) too narrow in a place, {18} place(s) with a new piece of way and {19} without, {20:0} m in touch; made in {13} frame(s), {14:0.0} ms, at most {15:0.00} ms in one",
                SkiLog.Ent(n.Gate), drives, n.Night.Drives.Count, stops, km, drives > 0 ? slow : 0f, fast, last / SnowcatWindow.HourS, n.Input.WindowS / SnowcatWindow.HourS,
                n.FromLoad ? " (loaded in the night)" : "", dropped, meets, n.Input.Boxes.Count, n.Frames, n.Ms, n.MostMs, n.Input.Pipes.Count, n.Night.NarrowTrails, n.Night.Mended,
                n.Night.Unmended, touch));
        }

        // ---- the props ----------------------------------------------------------------------------------------------------------------

        /// <summary>Where a snowcat is now. True while it is out.</summary>
        private static bool PlaceOf(Cat c, double timeS, out SnowcatPlace place)
        {
            float t = c.Drive != null ? (float)(timeS - c.Night.AnchorS) : -1f;
            bool isOut = c.Drive != null && t > c.Drive.StartS && t < c.Drive.EndS;
            place = isOut ? c.Drive.At(t) : new SnowcatPlace { At = c.Home, YawRad = c.HomeYaw };
            return isOut;
        }

        /// <summary>At most one new entity a pass.</summary>
        private void SpawnOneCat(double timeS)
        {
            if (!m_ShedsShown)
                return;
            foreach (Cat c in m_Cats)
            {
                if (c.Prop != Entity.Null && !EntityManager.Exists(c.Prop))
                    c.Prop = Entity.Null;
                if (c.Lamp != Entity.Null && !EntityManager.Exists(c.Lamp))
                    c.Lamp = Entity.Null;
                uint seed = math.max(1u, math.hash(new int3(c.Shed.Building.Index, c.Shed.Building.Version, c.Bay)) & 0xFFFFu);
                if (c.Prop == Entity.Null)
                {
                    TerrainHeightData heights = m_Terrain.GetHeightData();
                    if (!heights.isCreated)
                        return;
                    PlaceOf(c, timeS, out SnowcatPlace p);
                    c.Ground = default;
                    if (!PoseAt(p.At, p.YawRad, 0.0, ref c.Ground, ref heights, out float3 position, out quaternion rotation))
                        return;
                    c.Prop = PrefabLookup.SpawnLiveProp(EntityManager, m_Prefab, m_LiveArchetype, m_Archetype, new Transform(position, rotation), (ushort)seed);   // perf-sync-ok: once per bought groomer and load, one a pass
                    c.LastPosition = position;
                    c.LastWriteS = timeS;
                    c.SinceWrite = 0;
                    c.WriteNow = false;
                    return;
                }
                if (c.Lamp == Entity.Null && m_LampPrefab != Entity.Null)
                {
                    Transform at = c.Shed.At;
                    float3 local = new float3(SnowcatBays.X(c.Bay), SnowcatBays.LampY, SnowcatBays.LampZ);
                    var lamp = new Transform(at.m_Position + math.mul(at.m_Rotation, local), at.m_Rotation);
                    c.Lamp = PrefabLookup.SpawnLiveProp(EntityManager, m_LampPrefab, m_LampLive, m_LampArchetype, lamp, (ushort)seed);   // perf-sync-ok: once per bought groomer and load, one a pass
                    return;
                }
            }
        }

        /// <summary>The bay lamps are vanilla props: they follow the game's Night flag, and a prop outside the search tree reads it only when
        /// it is told (RefreshLights).</summary>
        private void RefreshLamps(double timeS)
        {
            bool night = m_EffectFlags.GetData().m_IsNightTime;
            if (!m_HaveLampNight || night != m_LampNight)
            {
                m_HaveLampNight = true;
                m_LampNight = night;
                m_LampPasses = LightSettlePasses;
                m_NextLampS = timeS;
            }
            if (m_LampPasses <= 0 || timeS < m_NextLampS)
                return;
            m_LampPasses--;
            m_NextLampS = timeS + LightPassS;
            m_Stamp.Clear();
            foreach (Cat c in m_Cats)
                m_Stamp.Add(c.Lamp);
            StampLights();
        }

        /// <summary>The snowcats' part of MoveProps: the ones that are out by distance, the parked ones when their ground may have moved.</summary>
        private void MoveCats(double timeS, double passDtS, bool clockMoved, bool haveCamera, float3 camera, ref TerrainHeightData heights)
        {
            m_CatsShown = 0;
            foreach (Cat c in m_Cats)
            {
                if (c.Prop == Entity.Null)
                    continue;
                m_CatsShown++;
                if (!clockMoved && !c.WriteNow)
                    continue;
                bool isOut = PlaceOf(c, timeS, out SnowcatPlace p);
                c.WriteNow |= isOut != c.WasOut;
                c.WasOut = isOut;
                c.SinceWrite++;
                int stride = ParkedPasses;
                if (isOut)
                    stride = LiftMoverMath.StrideFor(haveCamera ? math.distance(camera, c.LastPosition) : 0f, math.max(p.SpeedMps, GroomerRules.SpeedMps), passDtS,
                                                     LiftMoverMath.PaceSettings.Default);
                if (c.SinceWrite < stride && !c.WriteNow)
                    continue;
                if (!PoseAt(p.At, p.YawRad, timeS - c.LastWriteS, ref c.Ground, ref heights, out float3 position, out quaternion rotation))
                    continue;
                c.SinceWrite = 0;
                c.WriteNow = false;
                c.LastWriteS = timeS;
                c.LastPosition = position;
                m_Writes.Add(new PoseWrite { Prop = c.Prop, Position = position, Rotation = rotation });
            }
        }
    }
}
