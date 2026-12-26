// Avalanches outside the ski areas (option "Avalanches across the whole map"): real slides on the paths of SkiAvalancheMapSystem's danger
// map. The rules: MapSlideRules. What it needs of the resort: IMapSlideHost.
//   Hour     the danger of the snow at the paths' heights, once a game hour, and a dice for the whole city (.Hour.cs).
//   Slide    Due (the warning runs, when the city has early warning) -> Running (cloud, front; each building is hit as the front reaches
//            it) -> Lying (debris until it melts into the city's own winter). Several at once, never on the same ground.
//   Damage   the game's own: a Damage event, at 100 % its Destroy flow (ruin, icon, rescue, rebuild). What the game never destroys stays.
//   Saved    SkiMapSlide rows on the city entity while something goes on. Everything else is the game's own data.
// Option off, or nothing going on: one test per update. EngineNotes/SkiMapSlideSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiMapSlideSystem : GameSystemBase
    {
        public const int Interval = 16;
        public const int HitsPerUpdate = 8;   // buildings in one update: a large slide in a town is spread over its run

        /// <summary>A row's part that is not saved.</summary>
        private sealed class Live
        {
            public Entity Key;
            public AvalancheZone Slide;
            public float2[] Path, Walk, Sides;  // Sides: how wide its snow lies (SlideWidthRules), for the look and for what it hits
            public readonly List<SlideRow> Snow = new List<SlideRow>();
            public List<MapSlideHit> Hits;      // Running: its buildings by the front's arrival; null until asked
            public readonly List<Entity> Edges = new List<Entity>();
            public HashSet<Entity> Inside;
            public int Next, Damaged, Destroyed, Spared;
            public Entity Struck;               // the first building it destroyed, else the first one it damaged
            public float Pace = 1f;
        }

        private enum Ask : byte { None, Sizes, Start, Test }

        internal static SkiMapSlideSystem Current { get; private set; }

        private SimulationSystem m_Simulation;
        private CitySystem m_City;
        private EntityArchetype m_DamageEvent;
        private readonly List<Live> m_Live = new List<Live>();   // one per row, in the buffer's order
        private readonly List<AvalancheZone> m_Slides = new List<AvalancheZone>();
        private readonly List<MapSlideHit> m_Hits = new List<MapSlideHit>();
        private readonly List<float3> m_Points = new List<float3>();
        private readonly List<SlideRow> m_Rows = new List<SlideRow>();   // the asked slides' snow
        private readonly HashSet<Entity> m_Inside = new HashSet<Entity>();
        private Ask m_Ask;
        private Live m_Asked;                 // Ask.Start: the slide that asked
        private int m_Keys;
        private bool m_Game, m_Disabled, m_Looked;
        private ErrorLatch m_Error;
        private int m_Ran, m_Damages, m_Destroys, m_Spares;
        private double m_MaxMs;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => Interval;

        protected override void OnCreate()
        {
            base.OnCreate();
            Current = this;
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_DamageEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Event>(), ComponentType.ReadWrite<Damage>());
            CreateWarning();
            Mod.Log.Info($"{nameof(SkiMapSlideSystem)} created");
        }

        protected override void OnDestroy()
        {
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Game = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = m_Looked = false;
            m_Live.Clear();   // the looks went with the old city (TrailRibbonSystem.ClearAll)
            m_Ask = Ask.None;
            m_Ran = m_Damages = m_Destroys = m_Spares = 0;
            m_MaxMs = 0.0;
            ResetHour();
            ResetTest();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiMapSlideSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                Entity city = m_City.City;
                if (city == Entity.Null)
                    return;
                if (!m_Looked)
                {
                    m_Looked = true;
                    m_Live.Clear();
                    if (EntityManager.TryGetBuffer(city, true, out DynamicBuffer<SkiMapSlide> saved))
                        for (int i = 0; i < saved.Length; i++)
                            m_Live.Add(NewLive());
                }
                if (!SkiResortSettings.AvalanchesWholeMapOn)
                {
                    if (m_Live.Count > 0)
                        DropAll(city, "the option is off");
                    ResetHour();
                    m_Ask = Ask.None;
                    return;
                }
                SkiAvalancheMapSystem map = SkiAvalancheMapSystem.Current;
                IMapSlideHost host = MapSlideHost.Current;
                if (map == null || host == null || !map.Ready)
                    return;   // the first scan runs
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                uint now = m_Simulation.frameIndex;
                Answer(city, map, host, now);
                if (m_Live.Count > 0)
                    StepRows(city, map, host, now);
                StepHour(city, map, host);
                m_MaxMs = Math.Max(m_MaxMs, SkiFrameCost.Ms(t0));
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiMapSlideSystem), " — no avalanches outside the ski areas until the next game load", e);
            }
        }

        private Live NewLive() => new Live { Key = new Entity { Index = -2 - m_Keys++, Version = 1 } };

        private static AvalancheZone ZoneOf(in SkiMapSlide r) => new AvalancheZone { Release = r.Release, LengthM = r.LengthM, HalfM = r.HalfWidthM, Size = r.m_Size };

        /// <summary>The slide's path over the scan's ground. False without a slope there (the ground changed).</summary>
        private bool Walk(SkiAvalancheMapSystem map, in SkiMapSlide r, Live live)
        {
            if (live.Path != null)
                return true;
            Func<float2, float> h = map.Ground();
            live.Slide = ZoneOf(r);
            m_Points.Clear();
            live.Path = MapSlideRules.Lay(h, ref live.Slide, m_Points);
            if (live.Path == null)
                return false;
            live.Snow.Clear();
            live.Sides = MapSlideRules.Cover(h, ref live.Slide, live.Path, live.Snow);
            live.Walk = SlidePathRules.Walk(h, r.Release, math.max(r.LengthM, AvalancheCloudRules.CloudPathM));
            return true;
        }

        private MapSlideView ViewOf(in SkiMapSlide r, Live live) => new MapSlideView
        {
            Key = live.Key, Walk = live.Walk, Sides = live.Sides, Zone = live.Slide, Rows = live.Snow, Release = r.Release, LengthM = r.LengthM, HalfM = r.HalfWidthM, Size = r.m_Size,
            StartFrame = (uint)r.m_StartFrame, Pace = live.Pace, UntilFrame = r.m_UntilFrame,
        };

        // ------------------------------------------------------------------------------------------------ rows

        private void StepRows(Entity city, SkiAvalancheMapSystem map, IMapSlideHost host, uint now)
        {
            if (!EntityManager.TryGetBuffer(city, false, out DynamicBuffer<SkiMapSlide> rows) || rows.Length != m_Live.Count)
            {
                m_Live.Clear();   // another tool cleared them; an open question is still answered (Start finds no row)
                m_Looked = false;
                return;
            }
            for (int i = rows.Length - 1; i >= 0; i--)
            {
                SkiMapSlide r = rows[i];
                Live live = m_Live[i];
                bool drawn = live.Path != null;
                if (r.m_State < SkiMapSlide.Due || r.m_State > SkiMapSlide.Lying)
                    continue;   // a later build's
                string drop = r.m_State != SkiMapSlide.Lying && !host.DisastersOn ? "the city's Natural disasters setting is off" :
                    r.m_State == SkiMapSlide.Lying && !AvalancheRules.FrameAfter(r.m_UntilFrame, now) ? "its snow is gone" :
                    !Walk(map, r, live) ? "no slope there any more" : null;
                if (drop != null)
                {
                    Mod.Log.Info($"Map slide {Id(live)}: ends ({drop})");
                    RemoveRow(city, i);
                    if (!EntityManager.HasBuffer<SkiMapSlide>(city))
                        return;
                    rows = EntityManager.GetBuffer<SkiMapSlide>(city);
                    continue;
                }
                if (r.m_State == SkiMapSlide.Due)
                {
                    if ((int)(now - (uint)r.m_StartFrame) >= 0 && live.Hits == null)
                        AskStart(map, live);
                    continue;
                }
                if (!drawn && r.m_State == SkiMapSlide.Running)
                    live.Pace = host.Pace;
                if (!drawn)
                    host.Show(ViewOf(r, live), false);   // after a load
                if (r.m_State == SkiMapSlide.Running)
                {
                    if (live.Hits == null)
                        AskStart(map, live);
                    else
                        Run(ref r, i, live, city, host, now);
                    if (EntityManager.TryGetBuffer(city, false, out rows))   // an event entity was made: the buffer moved
                        rows[i] = r;
                    else
                        return;
                }
            }
        }

        private void AskStart(SkiAvalancheMapSystem map, Live live)
        {
            if (m_Ask != Ask.None)
                return;
            m_Slides.Clear();
            m_Points.Clear();
            m_Rows.Clear();
            AvalancheZone s = live.Slide;
            if (MapSlideRules.Lay(map.Ground(), ref s, m_Points) == null)
                return;
            s.RowFrom = 0;
            m_Rows.AddRange(live.Snow);   // the very snow that is drawn
            m_Slides.Add(s);
            if (!map.AskReach(m_Slides, m_Points, m_Rows))
                return;
            m_Ask = Ask.Start;
            m_Asked = live;
        }

        /// <summary>The map's answer, for the one who asked.</summary>
        private void Answer(Entity city, SkiAvalancheMapSystem map, IMapSlideHost host, uint now)
        {
            if (!map.Asked)
                m_Ask = Ask.None;   // the option went off and on in a paused game: the map dropped the question
            if (m_Ask == Ask.None || !map.ReachDone(m_Slides, m_Hits, m_Inside))
                return;
            Ask ask = m_Ask;
            m_Ask = Ask.None;
            if (ask == Ask.Sizes)
                Choose(city, host, now);
            else if (ask == Ask.Test)
                AnswerTest(city, host, now);
            else
                Start(city, host, now);
        }

        /// <summary>The Due row that asked starts, or a Running one of the save goes on. Nothing when it is gone meanwhile.</summary>
        private void Start(Entity city, IMapSlideHost host, uint now)
        {
            if (!EntityManager.TryGetBuffer(city, false, out DynamicBuffer<SkiMapSlide> rows) || rows.Length != m_Live.Count)
                return;
            for (int i = 0; i < rows.Length; i++)
            {
                SkiMapSlide r = rows[i];
                Live live = m_Live[i];
                if (live != m_Asked || (r.m_State != SkiMapSlide.Due && r.m_State != SkiMapSlide.Running))
                    continue;
                if (m_Slides[0].Own != 0)   // Running too: something of the ski area was built there in the pause after a load
                {
                    Mod.Log.Info($"Map slide {Id(live)}: ends, its path now touches a ski area");
                    RemoveRow(city, i);
                    return;
                }
                live.Hits = new List<MapSlideHit>();
                foreach (MapSlideHit h in m_Hits)
                    if (h.Kind == AvalancheZone.Building)
                        live.Hits.Add(h);
                    else
                        live.Edges.Add(h.Entity);
                live.Hits.Sort((a, b) => a.AlongM != b.AlongM ? a.AlongM.CompareTo(b.AlongM) : a.Entity.Index.CompareTo(b.Entity.Index));
                live.Inside = new HashSet<Entity>(m_Inside);
                if (r.m_State == SkiMapSlide.Running)
                {
                    while (live.Next < live.Hits.Count && (int)(live.Hits[live.Next].AlongM * 100f) <= r.m_FrontCm)
                        live.Next++;
                    return;
                }
                r.m_State = SkiMapSlide.Running;
                r.m_StartFrame = (int)now;
                r.m_UntilFrame = AvalancheRules.FrameIn(now, AvalancheSizeRules.ClearHours(r.m_Size, false));
                rows[i] = r;
                live.Pace = host.Pace;
                m_Ran++;
                Mod.Log.Info(FormattableString.Invariant(
                    $"Map slide {Id(live)}: size {r.m_Size} from ({r.Release.x:F0}, {r.Release.y:F0}), {r.LengthM:F0} m down, {live.Slide.DropM:F0} m lower at its end; {live.Hits.Count} building(s) and {live.Edges.Count} road, track or path edge(s) in its way"));
                host.Show(ViewOf(r, live), r.m_Size > AvalancheSizeRules.Min);
                return;
            }
        }

        /// <summary>The front's next stretch: every building it has come to. At its end the roads and tracks slow down. The row
        /// is written before each step that can fail: a load must not hit a building twice.</summary>
        private void Run(ref SkiMapSlide r, int row, Live live, Entity city, IMapSlideHost host, uint now)
        {
            float t = (int)(now - (uint)r.m_StartFrame) / (float)AvalancheCloudRules.FramesPerSecond;   // the simulation clock, as all damage: in a slow city the drawn front is ahead (ResortBatch AV-C15)
            int left = HitsPerUpdate;
            while (live.Next < live.Hits.Count && left > 0 && MapSlideRules.FrontS(live.Hits[live.Next].AlongM, r.LengthM) <= t)
            {
                MapSlideHit h = live.Hits[live.Next++];
                r.m_FrontCm = (int)(h.AlongM * 100f);
                Put(city, row, r);
                left--;
                switch (Hit(h, r.m_Size, live, city, host, true, out _, out _))
                {
                    case MapSlideFate.Damage:
                        if (live.Damaged++ == 0 && live.Destroyed == 0)
                            live.Struck = h.Entity;
                        break;
                    case MapSlideFate.Destroy:
                        if (live.Destroyed++ == 0)
                            live.Struck = h.Entity;
                        break;
                    case MapSlideFate.People:
                    case MapSlideFate.Busy: live.Spared++; break;
                }
            }
            if (live.Next < live.Hits.Count || t < AvalancheCloudRules.StaggerS(r.LengthM))
                return;
            r.m_State = SkiMapSlide.Lying;
            Put(city, row, r);
            m_Damages += live.Damaged;
            m_Destroys += live.Destroyed;
            m_Spares += live.Spared;
            EndWarning(city);
            if (AvalancheSizeRules.Harms(r.m_Size))
                host.LayDebris(ViewOf(r, live), AvalancheSizeRules.ClearHours(r.m_Size, false), live.Edges);
            if (live.Destroyed + live.Damaged > 0)
                host.Tell(ViewOf(r, live), live.Struck, live.Destroyed, live.Damaged);
            Mod.Log.Info($"Map slide {Id(live)}: down; {live.Destroyed} building(s) destroyed, {live.Damaged} damaged, {live.Spared} spared (people in them, or the ski area's)");
            live.Hits.Clear();
            live.Edges.Clear();
            live.Next = 0;
        }

        /// <summary>What the slide does to a building, and with <paramref name="act"/> does it: the game's own storm damage (WeatherDamageSystem),
        /// with the city's disaster damage modifier.</summary>
        private MapSlideFate Hit(in MapSlideHit h, byte size, Live live, Entity city, IMapSlideHost host, bool act, out float damage, out float total)
        {
            Entity b = h.Entity;
            damage = total = 0f;
            bool gone = !EntityManager.Exists(b) || !EntityManager.HasComponent<Building>(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Destroyed>(b) ||
                        EntityManager.HasComponent<Temp>(b) || EntityManager.HasComponent<Placeholder>(b) || EntityManager.HasComponent<Game.Objects.OutsideConnection>(b);
            float integrity = host.Integrity(h.Prefab);
            if (!gone)
            {
                damage = MapSlideRules.DamageOf(size, h.Force, integrity);
                if (EntityManager.TryGetBuffer(city, true, out DynamicBuffer<CityModifier> mods))
                    CityUtils.ApplyModifier(ref damage, mods, CityModifierType.DisasterDamageRate);
                Damaged was = EntityManager.TryGetComponent(b, out Damaged d) ? d : default;   // perf-sync-ok: per building in a map slide's path (rare)
                was.m_Damage.x += damage;
                total = ObjectUtils.GetTotalDamage(was);
            }
            HashSet<Entity> inside = live != null ? live.Inside : m_Inside;
            MapSlideFate fate = MapSlideRules.FateOf(gone, integrity, !SkiResortSettings.AvalancheInjuriesOn, inside.Contains(b), !gone && host.Busy(b), damage, total);
            if (!act || (fate != MapSlideFate.Damage && fate != MapSlideFate.Destroy))
                return fate;
            if (fate == MapSlideFate.Destroy)
                return host.Destroy(b, h.Prefab, live.Key) ? fate : MapSlideFate.Gone;
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_DamageEvent, created);
                EntityManager.SetComponentData(created[0], new Damage(b, new float3(damage, 0f, 0f)));
            }
            Mod.Log.Info($"Map slide {Id(live)}: \"{host.NameOf(b, h.Prefab)}\" ({b.Index}:{b.Version}) damaged by {damage * 100f:F0} %, now {total * 100f:F0} %");
            return fate;
        }

        private void Put(Entity city, int row, in SkiMapSlide r)
        {
            if (EntityManager.TryGetBuffer(city, false, out DynamicBuffer<SkiMapSlide> rows) && row < rows.Length)
                rows[row] = r;
        }

        private static int Id(Live live) => -1 - live.Key.Index;

        private void AddRow(Entity city, SkiMapSlide r)
        {
            DynamicBuffer<SkiMapSlide> rows = EntityManager.HasBuffer<SkiMapSlide>(city) ? EntityManager.GetBuffer<SkiMapSlide>(city) : EntityManager.AddBuffer<SkiMapSlide>(city);
            rows.Add(r);
            m_Live.Add(NewLive());
        }

        private void RemoveRow(Entity city, int i)
        {
            MapSlideHost.Current?.Hide(m_Live[i].Key);
            m_Live.RemoveAt(i);
            DynamicBuffer<SkiMapSlide> rows = EntityManager.GetBuffer<SkiMapSlide>(city);
            rows.RemoveAt(i);
            if (rows.Length == 0)
                EntityManager.RemoveComponent<SkiMapSlide>(city);
            EndWarning(city);
        }

        private void DropAll(Entity city, string why)
        {
            Mod.Log.Info($"Map slides: {m_Live.Count} dropped ({why}); what they did to the city stays");
            foreach (Live live in m_Live)
                MapSlideHost.Current?.Hide(live.Key);
            m_Live.Clear();
            EntityManager.RemoveComponent<SkiMapSlide>(city);
            EndWarning(city);
        }
    }
}
