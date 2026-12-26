// The snow load of the start zones in the city (rules: SlopeLoadRules.cs, saved: SkiTrailLoad.cs). Main thread, in the hourly pass.
//   Count     every pass adds the hours since the last one. A slide or a blast takes the load away (LoadSlid, LoadCleared).
//   Clearing  the patrol clears its trails from RoutineM on before the lifts open, without a closure, also those that the player closed. A cannon that
//             protects a trail alone fires a shot for it (CannonDayRules.Step, due).
//   High      a patrol or cannon trail whose blast would bring a real slide down stays closed. No slide comes down there by itself. The blast comes before the lifts open when only
//             snow, trees and trails lie in its way. Else the hub shows what does, and the player decides (ChooseLoad).
//   Blast     never with people on the trail or in the way. It is the slide of SkiHazardSystem.Slide.cs, with everything that one does.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One trail with a high snow load as the hub shows it (bindings.ts SnowLoad).</summary>
    internal struct SnowLoad : IEquatable<SnowLoad>
    {
        public Entity Trail, Sign;
        public string Name;
        public LoadHold State;
        public byte Size;                      // of the slide
        public int Buildings, Roads, Lifts;    // it reaches these; 0 for Bare
        public int Cost;                       // of the blast: the cannon's gas, or the patrol
        public bool Cannon, CanPay;

        public bool Equals(SnowLoad o) =>
            Trail == o.Trail && Sign == o.Sign && Name == o.Name && State == o.State && Size == o.Size && Buildings == o.Buildings && Roads == o.Roads &&
            Lifts == o.Lifts && Cost == o.Cost && Cannon == o.Cannon && CanPay == o.CanPay;
    }

    public sealed partial class SkiHazardSystem
    {
        private struct HighLoad
        {
            public LoadHold State;
            public byte Size;
            public int Buildings, Roads, Lifts;
            public int SeenDay;     // the day and the trails for which the things in the way were counted
            public int SeenTrails;
            public uint NextTry;    // of an ordered or automatic blast that waits for people

            public bool Clear => Buildings + Roads + Lifts == 0;

            public bool ReachesMore(in HighLoad seen) => Buildings > seen.Buildings || Roads > seen.Roads || Lifts > seen.Lifts;
        }

        private const uint LoadTryFrames = 1024;

        private readonly Dictionary<Entity, HighLoad> m_High = new Dictionary<Entity, HighLoad>();
        private readonly List<SnowLoad> m_Loads = new List<SnowLoad>(), m_LoadsNew = new List<SnowLoad>();
        private readonly Dictionary<Entity, bool> m_PatrolRests = new Dictionary<Entity, bool>();   // this pass, per ski area
        private int m_LoadsCleared, m_LoadBlasts;
        private bool m_HoldsMoved;   // this pass: the lifts read a held trail in another way than one under control

        /// <summary>The hub's rows, and a number that moves with them. Main thread.</summary>
        internal IReadOnlyList<SnowLoad> Loads => m_Loads;
        internal int LoadRevision { get; private set; }

        private void ResetLoads()
        {
            m_High.Clear();
            m_PatrolRests.Clear();
            m_LoadsCleared = m_LoadBlasts = 0;
            ClearLoads();
        }

        private void ClearLoads()
        {
            if (m_Loads.Count > 0)
                LoadRevision++;
            m_Loads.Clear();
        }

        /// <summary>A blast on this trail waits for the pass or for the player, and it is closed.</summary>
        internal bool IsHeld(Entity trail) => m_High.TryGetValue(trail, out HighLoad l) && SlopeLoadRules.Holds(l.State);

        // ------------------------------------------------------------------------------------------------ the count

        /// <summary>The load of <paramref name="trail"/> at this pass. A patrol that rests for the season still clears the zones before its area opens.
        /// <paramref name="debris"/>: debris lies on the trail, so nobody can clear its zone.</summary>
        private float LoadStep(Entity trail, in TrailMemo m, bool debris, float[] precip, float[] ambient, int hourNow, float baseH, float lapse, float freezing)
        {
            if (!CanSlide(m))
                return 0f;
            if (!EntityManager.TryGetComponent(trail, out SkiTrailLoad had))
            {
                EntityManager.AddComponentData(trail, SkiTrailLoad.New(hourNow));   // SPARE-OK: a trail that has none. perf-sync-ok: once in a trail's life
                return 0f;
            }
            if (had.m_Hour == hourNow)
                return had.LoadM;
            float load = SlopeLoadRules.Until(had.LoadM, had.m_Hour, hourNow, precip, ambient, m.StartY, baseH, lapse, freezing);
            if (load > SlopeLoadRules.RoutineM && !m.Covered && PatrolRests(m.Gate))
                load = SlopeLoadRules.RoutineM;
            int since = SlopeLoadRules.HoursSince(had.m_Hour, hourNow, precip?.Length ?? 0);
            int skipped = m.Covered && !debris && LargeOn && since <= SlopeLoadRules.GapHours ? had.m_Flags & SkiTrailLoad.FlagSkipped : 0;
            load = SlopeLoadRules.Capped(load, m.Covered, skipped != 0, LargeOn, since);
            int choice = load >= SlopeLoadRules.HighM ? had.m_Flags & (SkiTrailLoad.FlagOrdered | SkiTrailLoad.FlagKept) : 0;
            EntityManager.SetComponentData(trail, had.With(load, hourNow, choice | skipped));   // perf-sync-ok: once a game hour; only the main thread writes this type
            return load;
        }

        private bool PatrolRests(Entity gate)
        {
            if (gate == Entity.Null)
                return false;
            if (!m_PatrolRests.TryGetValue(gate, out bool rests))
            {
                m_CannonOffSeason ??= World.GetExistingSystemManaged<OffSeasonStaffSystem>();
                m_PatrolRests[gate] = rests = m_Attraction.PatrolRests(gate, m_CannonOffSeason);
            }
            return rests;
        }

        private void SetLoad(Entity trail, float loadM, int flags = 0)
        {
            if (EntityManager.TryGetComponent(trail, out SkiTrailLoad had))
                EntityManager.SetComponentData(trail, had.With(loadM, had.m_Hour, flags));   // perf-sync-ok: once a slide or a blast; only the main thread writes this type
            if (m_Memo.TryGetValue(trail, out TrailMemo m))
            {
                m.LoadM = loadM;
                m_Memo[trail] = m;
            }
            m_High.Remove(trail);
        }

        /// <summary>A slide of <paramref name="size"/> came down on <paramref name="trail"/>.</summary>
        private void LoadSlid(Entity trail, byte size)
        {
            if (m_Memo.TryGetValue(trail, out TrailMemo m))
                SetLoad(trail, SlopeLoadRules.Left(m.LoadM, size));
        }

        /// <summary>The patrol or a cannon cleared the zone.</summary>
        private void LoadCleared(Entity trail)
        {
            if (!m_Memo.TryGetValue(trail, out TrailMemo m) || !(m.LoadM > 0f))
                return;
            m_LoadsCleared++;
            SetLoad(trail, 0f);
        }

        /// <summary>The player chose "stay closed" this morning, so the snow stays.</summary>
        private void LoadSkipped(Entity trail)
        {
            if (EntityManager.TryGetComponent(trail, out SkiTrailLoad had) && (had.m_Flags & SkiTrailLoad.FlagSkipped) == 0)
                EntityManager.SetComponentData(trail, had.With(had.LoadM, had.m_Hour, had.m_Flags | SkiTrailLoad.FlagSkipped));   // perf-sync-ok: after a click, once a trail; only the main thread writes this type
        }

        /// <summary>The patrol's work on a morning without a control closure.</summary>
        private void ClearRoutine(Entity trail, in TrailMemo m, double hourOfDay)
        {
            if (m.Covered && !m.CannonOnly && m.LoadM >= SlopeLoadRules.RoutineM && AvalancheMorningRules.QuietWindow(hourOfDay) && !m_High.ContainsKey(trail) &&
                !m_Reason.ContainsKey(trail) && m_Carriers.CarriersOn(trail) == 0)
                LoadCleared(trail);
        }

        // ------------------------------------------------------------------------------------------------ a high load

        /// <summary>A large slide can come down here at all: both settings that let a natural one do harm are on.</summary>
        private bool LargeOn => SkiResortSettings.AvalanchesOn && NaturalDisastersOn;

        /// <summary>What a high load means for <paramref name="trail"/> at this pass. True: it is closed for it (IsHeld).</summary>
        private bool HoldStep(Entity trail, in TrailMemo m, in SkiTrailHazard hz, uint now, int dayKey)
        {
            bool before = IsHeld(trail), held = HoldNow(trail, m, hz, now, dayKey);
            m_HoldsMoved |= before != held;
            return held;
        }

        private bool HoldNow(Entity trail, in TrailMemo m, in SkiTrailHazard hz, uint now, int dayKey)
        {
            bool was = m_High.TryGetValue(trail, out HighLoad l);
            byte size = m.LoadM >= SlopeLoadRules.HighM && LargeOn && !TrailHazardEditRules.Lies(hz, now)
                ? (byte)math.min((int)SlopeLoadRules.BlastSize(m.LoadM), (int)MaxSizeOn(trail, m)) : (byte)0;
            if (size < SlopeLoadRules.LargeSize)
            {
                m_High.Remove(trail);
                return false;
            }
            bool closed = PlayerClosedTrail(trail);
            int choice = EntityManager.TryGetComponent(trail, out SkiTrailLoad saved) ? saved.m_Flags : 0;
            if (!m.Covered || closed)
            {
                if ((choice & SkiTrailLoad.FlagOrdered) != 0)
                    SetChoice(trail, 0);   // nobody can carry out the order now: the next patrol, or the open trail, asks again
                m_High[trail] = new HighLoad { State = m.Covered ? LoadHold.Closed : LoadHold.Bare, Size = size, SeenDay = int.MinValue };
                return false;
            }
            if (l.Size != size || l.SeenDay != dayKey || l.SeenTrails != m_Trails.Version)
            {
                HighLoad seen = l;
                l.Size = size;
                l.SeenDay = dayKey;
                l.SeenTrails = m_Trails.Version;
                CountReach(trail, m, ref l);
                if ((choice & SkiTrailLoad.FlagOrdered) != 0 && (seen.State != LoadHold.Ordered || l.Size > seen.Size || l.ReachesMore(seen)))
                {
                    choice = 0;   // more than the player was told, or not known after a load: ask again
                    SetChoice(trail, 0);
                }
            }
            LoadHold next = StateOf(choice, l.Clear);
            if (next != l.State)
                Mod.Log.Info($"Hazard [load] \"{NameOf(trail)}\" stays closed: {m.LoadM:F1} m of snow lies in its start zone, a blast starts a size {size} avalanche " +
                             $"({l.Buildings} building(s), {l.Roads} road(s) or track(s), {l.Lifts} lift(s) in its path): {next}");
            l.State = next;
            m_High[trail] = l;
            return true;
        }

        private static LoadHold StateOf(int choice, bool clear) =>
            SlopeLoadRules.StateOf(true, false, (choice & SkiTrailLoad.FlagOrdered) != 0, (choice & SkiTrailLoad.FlagKept) != 0, clear);

        /// <summary>What the slide of <paramref name="l"/>'s size reaches, by the tests that the slide itself uses.</summary>
        private TrailMemo CountReach(Entity trail, in TrailMemo m, ref HighLoad l)
        {
            TrailMemo aimed = Aimed(trail, m, l.Size);
            l.Buildings = l.Roads = l.Lifts = 0;
            if (aimed.Runout == null)
                return aimed;
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            string why = null;
            PathTargets(aimed, hits, lifts, ref why, out _, out l.Buildings);
            l.Lifts = lifts.Count;
            l.Roads = StreetsIn(aimed);
            return aimed;
        }

        /// <summary>The streets and tracks on which the aimed slide would leave debris.</summary>
        private int StreetsIn(in TrailMemo m)
        {
            HazardSlideRules.CorridorBounds(m.Runout, m.HalfWidthM + 5f, out float2 lo, out float2 hi);
            var samples = new float3[HazardWorldRules.EdgeSamples];
            var ground = new float[HazardWorldRules.EdgeSamples];
            var inSnow = new bool[HazardWorldRules.EdgeSamples];
            var sheds = new List<ShedBand>();
            var onGround = new List<int>(HazardWorldRules.EdgeSamples);
            var decks = new DeckReach(m);
            var found = new HashSet<Entity>();
            foreach (EntityQuery query in new[] { m_RoadQuery, m_TrackQuery })
                using (NativeArray<Entity> edges = EdgesIn(query, out NativeArray<Game.Net.Curve> curves))
                using (curves)
                    for (int i = 0; i < edges.Length; i++)
                        if (FateOf(edges[i], curves[i].m_Bezier, m, lo, hi, samples, inSnow, ground, sheds, onGround, decks, out _, out _) == RoadEdgeFate.Debris)
                            found.Add(StreetOf(edges[i]));
            return found.Count;
        }

        // ------------------------------------------------------------------------------------------------ the large blast

        /// <summary>Every update: a blast that is due and has a free way, then the hub's rows.</summary>
        private void LoadTick(uint now)
        {
            double hour = MorningHour;
            foreach (Entity trail in new List<Entity>(m_High.Keys))
            {
                HighLoad l = m_High[trail];
                bool due = l.State == LoadHold.Ordered || (l.State == LoadHold.Auto && AvalancheMorningRules.QuietWindow(hour));
                if (!due || (int)(now - l.NextTry) < 0 || !m_Memo.TryGetValue(trail, out TrailMemo m) || !EntityManager.Exists(trail))
                    continue;
                if (BlastLarge(trail, m, ref l, now))
                {
                    Published();
                    break;   // one per update
                }
                m_High[trail] = l;
                if (!SlopeLoadRules.Holds(l.State))
                    Published();
            }
            RefreshLoads();
        }

        /// <summary>The blast of a high load. False: people are in the way, or what it reaches grew since the player saw it, or the money is missing.</summary>
        private bool BlastLarge(Entity trail, in TrailMemo m, ref HighLoad l, uint now)
        {
            l.NextTry = now + LoadTryFrames;
            if (!LargeOn || PlayerClosedTrail(trail))
            {
                SetChoice(trail, 0);   // since the last pass: the order is void, and the next pass says what the trail is now
                l.State = LoadHold.Closed;
                return false;
            }
            if (m_Carriers.CarriersOn(trail) != 0 || !EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return false;
            if (l.State == LoadHold.Auto && m.CannonOnly)
            {
                ReadMorningLifts();
                if (!m_MorningOpen.Contains(m.Gate))
                    return false;   // as for its other shots: the area is open today
            }
            HighLoad seen = l;
            TrailMemo aimed = CountReach(trail, m, ref l);
            if (aimed.Runout == null)
                return false;
            if (l.ReachesMore(seen))
            {
                SetChoice(trail, 0);   // never more than the player was told: ask again
                l.State = StateOf(0, l.Clear);
                return false;
            }
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            if (Occupancy(trail, aimed, hits, lifts, out _, out int capped))
                return false;
            bool ordered = l.State == LoadHold.Ordered;
            Entity cannon = m.Cannon;
            if (cannon == Entity.Null && ordered && !PayBlast(m.Gate, AvalancheMorningRules.BlastCostPerTrail))
            {
                SetChoice(trail, 0);
                l.State = StateOf(0, l.Clear);
                return false;
            }
            m_LoadBlasts++;
            Mod.Log.Info($"Hazard [load] {(cannon != Entity.Null ? "the cannon " + SkiLog.Ent(cannon) : "the patrol")} blasts \"{NameOf(trail)}\" with {m.LoadM:F1} m of snow in its " +
                         $"start zone{(ordered ? ", as the player ordered" : "")}: size {l.Size}");
            if (SkiAvalancheCloudSystem.Current != null)
                SkiAvalancheCloudSystem.Current.Mouth = MouthOf(cannon);
            try
            {
                Bang(CloudPath(aimed.Slide));
                Slide(trail, aimed, hz, now, hits, lifts, 1.0, 0.0, capped);
            }
            finally
            {
                if (SkiAvalancheCloudSystem.Current != null)
                    SkiAvalancheCloudSystem.Current.Mouth = null;
            }
            if (cannon != Entity.Null)
            {
                Fired(cannon, m.Gate);
                NoteCannonShots();
            }
            return true;
        }

        // ------------------------------------------------------------------------------------------------ the hub

        private void SetChoice(Entity trail, int choice)
        {
            if (EntityManager.TryGetComponent(trail, out SkiTrailLoad had))
                EntityManager.SetComponentData(trail, had.With(had.LoadM, had.m_Hour, choice | (had.m_Flags & SkiTrailLoad.FlagSkipped)));   // perf-sync-ok: a click; only the main thread writes this type
        }

        /// <summary>The player's choice for a held trail: LoadHold.Ordered or LoadHold.Kept. Works while the game is paused. <paramref name="why"/>:
        /// what it did, or why not.</summary>
        internal bool ChooseLoad(Entity trail, LoadHold next, out string why)
        {
            why = "no large blast waits here";
            if (!m_Armed || m_Disabled || !m_SeenOn || !m_High.TryGetValue(trail, out HighLoad l) || !SlopeLoadRules.Holds(l.State) || !LargeOn || PlayerClosedTrail(trail) ||
                !m_Memo.TryGetValue(trail, out TrailMemo m))
                return false;
            if ((next != LoadHold.Ordered && next != LoadHold.Kept) || next == l.State)
            {
                why = $"{next} is not possible after {l.State}";
                return false;
            }
            if (next == LoadHold.Ordered)
            {
                HighLoad seen = l;
                CountReach(trail, m, ref l);
                bool more = l.ReachesMore(seen);
                if (more || !CanPayLoad(m))
                {
                    m_High[trail] = l;
                    RefreshLoads();
                    why = more ? "it reaches more than the hub showed" : "the city does not have the money";
                    return false;
                }
                l.NextTry = (uint)AvalancheRules.FrameIn(m_Simulation.frameIndex, AvalancheMorningRules.FirstBlastHours);
            }
            SetChoice(trail, next == LoadHold.Ordered ? SkiTrailLoad.FlagOrdered : SkiTrailLoad.FlagKept);
            l.State = next;
            m_High[trail] = l;
            RefreshLoads();
            why = $"{next}, size {l.Size}";
            Mod.Log.Info($"Hazard [load] \"{NameOf(trail)}\": the player chose {next}, size {l.Size}");
            return true;
        }

        private bool CanPayLoad(in TrailMemo m) => m.Cannon != Entity.Null || CityHas(AvalancheMorningRules.BlastCostPerTrail);

        private void RefreshLoads()
        {
            if (m_High.Count == 0 && m_Loads.Count == 0)
                return;
            m_LoadsNew.Clear();
            foreach (KeyValuePair<Entity, HighLoad> kv in m_High)
                if (m_Memo.TryGetValue(kv.Key, out TrailMemo m) && m.Gate != Entity.Null && EntityManager.Exists(kv.Key))
                {
                    HighLoad l = kv.Value;
                    bool bare = !SlopeLoadRules.Holds(l.State), cannon = m.Cannon != Entity.Null;
                    m_LoadsNew.Add(new SnowLoad
                    {
                        Trail = kv.Key, Sign = m.Gate, Name = NameOf(kv.Key), State = l.State, Size = l.Size, Buildings = l.Buildings, Roads = l.Roads, Lifts = l.Lifts,
                        Cannon = !bare && cannon, Cost = bare ? 0 : cannon ? AvalancheCannonRules.GasPerTrail : AvalancheMorningRules.BlastCostPerTrail, CanPay = !bare && CanPayLoad(m),
                    });
                }
            m_LoadsNew.Sort((a, b) => a.Trail.Index.CompareTo(b.Trail.Index));
            bool same = m_LoadsNew.Count == m_Loads.Count;
            for (int i = 0; same && i < m_Loads.Count; i++)
                same = m_LoadsNew[i].Equals(m_Loads[i]);
            if (same)
                return;
            m_Loads.Clear();
            m_Loads.AddRange(m_LoadsNew);
            LoadRevision++;
        }

        /// <summary>The counters for the "Hazard [cost]" line.</summary>
        private string LoadCounters() => $"snow load: start zones cleared {m_LoadsCleared}, large blasts {m_LoadBlasts}, high now {m_High.Count}";

        /// <summary>The dev bridge's read, and with <paramref name="setM"/> from 0 on its write, of a trail's load as JSON. The next pass takes it on.</summary>
        internal string DebugLoad(Entity trail, float setM)
        {
            if (!m_Memo.TryGetValue(trail, out TrailMemo m) || !EntityManager.TryGetComponent(trail, out SkiTrailLoad had))
                return "{\"any\":false}";
            if (setM >= 0f)
            {
                SetLoad(trail, setM, m.Covered && setM >= SlopeLoadRules.HighM ? SkiTrailLoad.FlagSkipped : 0);   // else the next hour caps it
                EntityManager.TryGetComponent(trail, out had);   // perf-sync-ok: the dev bridge only
                m_LastHour = int.MinValue;
            }
            m_High.TryGetValue(trail, out HighLoad l);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{{\"any\":true,\"loadM\":{0:F2},\"hour\":{1},\"flags\":{2},\"high\":{3},\"state\":\"{4}\",\"size\":{5},\"buildings\":{6},\"roads\":{7},\"lifts\":{8},\"covered\":{9}," +
                "\"cannonOnly\":{10},\"chanceFactor\":{11:F2},\"cleared\":{12},\"blasts\":{13}}}",
                had.LoadM, had.m_Hour, had.m_Flags, m_High.ContainsKey(trail) ? "true" : "false", l.State, l.Size, l.Buildings, l.Roads, l.Lifts, m.Covered ? "true" : "false",
                m.CannonOnly ? "true" : "false", SlopeLoadRules.ChanceFactor(had.LoadM), m_LoadsCleared, m_LoadBlasts);
        }
    }
}
