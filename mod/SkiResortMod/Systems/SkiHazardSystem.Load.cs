// The snow load of the start zones in the city (rules: SlopeLoadRules.cs, saved: SkiTrailLoad.cs). Main thread, in the hourly pass.
//   Count     every pass adds the hours since the last one. A slide or a blast takes the load away (LoadSlid, LoadCleared).
//   Clearing  the patrol clears its trails from RoutineM on before the lifts open, without a closure, also those that the player closed. A cannon that
//             protects a trail alone fires a shot for it (CannonDayRules.Step, due).
//   High      a patrol or cannon trail whose blast would bring a real slide down stays closed. The blast comes before the lifts open when only snow and
//             trees lie in its way. Else the hub shows what does (SkiHazardSystem.Reach.cs), and the player decides (ChooseLoad).
//   Blast     never with people on the trail or in the way, and never on more than the player was shown. It is the slide of SkiHazardSystem.Slide.cs.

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
        public byte Size;                      // of the slide; for Bare the largest that the slope can carry
        public int Buildings, Roads, Lifts;    // it reaches these
        public int Trails;                     // open ones that it buries, from SlopeLoadRules.TrailsFromSize on
        public Entity[] Named;                 // the first of the buildings, for the tooltip
        public int Cost;                       // of the blast: the cannon's gas, or the patrol
        public bool Cannon, CanPay;

        public bool Equals(SnowLoad o)
        {
            if (Trail != o.Trail || Sign != o.Sign || Name != o.Name || State != o.State || Size != o.Size || Buildings != o.Buildings || Roads != o.Roads || Lifts != o.Lifts ||
                Trails != o.Trails || Cost != o.Cost || Cannon != o.Cannon || CanPay != o.CanPay || Named.Length != o.Named.Length)
                return false;
            for (int i = 0; i < Named.Length; i++)
                if (Named[i] != o.Named[i])
                    return false;
            return true;
        }
    }

    public sealed partial class SkiHazardSystem
    {
        /// <summary>What a slide reaches, each thing by itself: one building in the place of another is new to the player.</summary>
        private sealed class Reach
        {
            public readonly List<Entity> Buildings = new List<Entity>(), Lifts = new List<Entity>(), Streets = new List<Entity>();
            public readonly List<Entity> Crossed = new List<Entity>();   // every trail under the snow
            public readonly List<Entity> Trails = new List<Entity>();    // of these: the open ones, for a slide that asks about them
            public Entity[] Named = Array.Empty<Entity>();

            public bool Clear => Buildings.Count + Streets.Count + Lifts.Count + Trails.Count == 0;

            public bool HasNew(Reach seen) => SlopeLoadRules.AnyNew(Buildings, seen.Buildings) || SlopeLoadRules.AnyNew(Streets, seen.Streets) ||
                                              SlopeLoadRules.AnyNew(Lifts, seen.Lifts) || SlopeLoadRules.AnyNew(Trails, seen.Trails);
        }

        private struct HighLoad
        {
            public LoadHold State;
            public byte Size, Want;   // as last counted, and as the last pass has it
            public Reach Path;        // as last counted; null: not counted yet
            public LoadOrder<Reach> Order;   // as the player approved it: only ChooseLoad writes it
            public bool Due;          // to be counted (again): no row and no blast before that
            public int SeenDay;       // the day and the trails of the count
            public int SeenTrails;
            public int SeenTerrain;   // and its ground and start zone: the zone moves some time after the terrain key
            public float4 SeenZone;
            public uint NextTry;      // of an ordered or automatic blast that waits for people

            public bool Clear => Path != null && Path.Clear;
        }

        private const uint LoadTryFrames = 1024;
        private const int MostNamed = 3;

        private readonly Dictionary<Entity, HighLoad> m_High = new Dictionary<Entity, HighLoad>();
        private readonly List<SnowLoad> m_Loads = new List<SnowLoad>(), m_LoadsNew = new List<SnowLoad>();
        private readonly Dictionary<Entity, bool> m_PatrolRests = new Dictionary<Entity, bool>();   // this pass, per ski area
        private int m_LoadsCleared, m_LoadBlasts, m_LoadTries;
        private bool m_OwnBlast;     // the slide in progress is the resort's own blast, ordered or automatic: no record of the ski area
        private bool m_HoldsMoved;   // this pass: the lifts read a held trail in another way than one under control

        /// <summary>The hub's rows, and a number that moves with them. Main thread.</summary>
        internal IReadOnlyList<SnowLoad> Loads => m_Loads;
        internal int LoadRevision { get; private set; }

        private void ResetLoads()
        {
            m_High.Clear();
            m_PatrolRests.Clear();
            m_LoadsCleared = m_LoadBlasts = m_LoadTries = 0;
            ResetCounts();   // SkiHazardSystem.Reach.cs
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

        /// <summary>With the large slides switched off no blast waits any more: every order and hold ends at once, not at the next pass, and the hub has no
        /// row for it. Each update, and before the hub reads the rows, so also while the game is paused.</summary>
        internal void EndLoadsWhenOff()
        {
            if (m_High.Count == 0 || LargeOn)
                return;
            foreach (Entity trail in m_High.Keys)
                SetChoice(trail, 0);
            m_High.Clear();
            ClearLoads();
            Published();
        }

        /// <summary>What a high load means for <paramref name="trail"/> at this pass. True: it is closed for it (IsHeld).</summary>
        private bool HoldStep(Entity trail, in TrailMemo m, in SkiTrailHazard hz, uint now, int dayKey)
        {
            bool before = IsHeld(trail), held = HoldNow(trail, m, hz, now, dayKey);
            m_HoldsMoved |= before != held;
            return held;
        }

        private bool HoldNow(Entity trail, in TrailMemo m, in SkiTrailHazard hz, uint now, int dayKey)
        {
            byte most = m.LoadM >= SlopeLoadRules.HighM && LargeOn && !TrailHazardEditRules.Lies(hz, now) ? LoadSize(trail, m) : (byte)0;
            if (most < SlopeLoadRules.LargeSize)
            {
                m_High.Remove(trail);
                return false;
            }
            m_High.TryGetValue(trail, out HighLoad l);
            bool closed = PlayerClosedTrail(trail);
            int choice = EntityManager.TryGetComponent(trail, out SkiTrailLoad saved) ? saved.m_Flags & (SkiTrailLoad.FlagOrdered | SkiTrailLoad.FlagKept) : 0;
            if (choice != 0 && (!m.Covered || closed))
            {
                choice = 0;   // nobody can carry it out now: the next patrol, or the open trail, asks again
                SetChoice(trail, 0);
            }
            l.State = SlopeLoadRules.StateOf(m.Covered, closed, (choice & SkiTrailLoad.FlagOrdered) != 0, (choice & SkiTrailLoad.FlagKept) != 0, l.Clear);
            l.Want = m.Covered ? (byte)math.min((int)SlopeLoadRules.BlastSize(m.LoadM), (int)most) : most;   // nature rolls its own size, up to the largest
            l.Due = l.State != LoadHold.Closed && (l.Path == null || l.Size != l.Want || l.SeenDay != dayKey || l.SeenTrails != m_Trails.Version ||
                                                       l.SeenTerrain != m_Trails.TerrainKey || !l.SeenZone.Equals(ZoneOf(m)));
            m_High[trail] = l;
            return SlopeLoadRules.Holds(l.State);
        }

        private static float4 ZoneOf(in TrailMemo m) => new float4(m.Release, m.ZoneEnd);

        /// <summary>The size of the blast on the ground of now: the pass can have one from before the last terraforming. False: the slope carries no large
        /// slide any more, so the hold ends, as in the next pass.</summary>
        private bool SizeNow(Entity trail, in TrailMemo m, ref HighLoad l)
        {
            byte most = TakeSize(trail, m);
            l.Size = l.Want = (byte)math.min((int)SlopeLoadRules.BlastSize(m.LoadM), (int)most);
            if (most >= SlopeLoadRules.LargeSize)
                return true;
            m_High.Remove(trail);
            return false;
        }

        private static LoadHold StateOf(int choice, bool clear) =>
            SlopeLoadRules.StateOf(true, false, (choice & SkiTrailLoad.FlagOrdered) != 0, (choice & SkiTrailLoad.FlagKept) != 0, clear);

        /// <summary>The order is void, and the hub shows the new facts with the question.</summary>
        private void AskAgain(Entity trail, ref HighLoad l)
        {
            SetChoice(trail, 0);
            l.State = StateOf(0, l.Clear);
        }

        // ------------------------------------------------------------------------------------------------ the large blast

        /// <summary>Every update: a blast that is due and has a free way, then the hub's rows. The counts come between the updates (CountTick).</summary>
        private void LoadTick(uint now)
        {
            EndLoadsWhenOff();
            if (LargeOn)
                WarmSize();   // SkiHazardSystem.Reach.cs
            double hour = MorningHour;
            foreach (Entity trail in new List<Entity>(m_High.Keys))
            {
                HighLoad l = m_High[trail];
                bool due = l.State == LoadHold.Ordered || (l.State == LoadHold.Auto && AvalancheMorningRules.QuietWindow(hour));
                if (!due || l.Due || (int)(now - l.NextTry) < 0 || !m_Memo.TryGetValue(trail, out TrailMemo m) || !EntityManager.Exists(trail))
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

        /// <summary>People on the trail, on one that the slide crosses, at a building or on a lift in its way. Only the known ones, so a try costs little. True
        /// in the first hour after a load, as in Occupancy.</summary>
        private bool PeopleAt(Entity trail, Reach path, uint now) =>
            (int)(now - m_LoadFrame) < (int)AvalancheRules.FramesPerHour || m_Carriers.CarriersOn(trail) != 0 || path.Crossed.Exists(t => m_Carriers.CarriersOn(t) != 0) ||
            path.Buildings.Exists(b => m_Riders.RidersAt(b) > 0) || path.Lifts.Exists(b => m_Riders.RidersOnCarriers(b) > 0);

        /// <summary>The blast of a high load. False: people are in the way, or it does more or costs more than the player saw, or the money is missing.
        /// True: it came, or the slope needs none any more.</summary>
        private bool BlastLarge(Entity trail, in TrailMemo m, ref HighLoad l, uint now)
        {
            l.NextTry = now + LoadTryFrames;
            m_LoadTries++;
            if (PlayerClosedTrail(trail))
            {
                SetChoice(trail, 0);   // since the last pass: the order is void
                l.State = LoadHold.Closed;
                return false;
            }
            if (PeopleAt(trail, l.Path, now) || !EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return false;
            if (l.State == LoadHold.Auto && m.CannonOnly)
            {
                ReadMorningLifts();
                if (!m_MorningOpen.Contains(m.Gate))
                    return false;   // as for its other shots: the area is open today
            }
            bool ordered = l.State == LoadHold.Ordered;
            Reach before = l.Path;
            if (!SizeNow(trail, m, ref l))
                return true;
            TrailMemo aimed = CountReach(trail, m, ref l);
            if (aimed.Runout == null)
                return false;
            if (ordered ? l.Order.Exceeded(l.Path.HasNew, l.Size, CostOf(m)) : l.Path.HasNew(before))
            {
                AskAgain(trail, ref l);
                return false;
            }
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            if (Occupancy(trail, aimed, hits, lifts, out _, out int capped))
                return false;
            Reach shown = l.Path;
            hits.RemoveAll(b => !shown.Buildings.Contains(b.Entity));   // with people inside one of them the slide would take the next one instead
            lifts.RemoveAll(b => !shown.Lifts.Contains(b));
            Entity cannon = m.Cannon;
            if (cannon == Entity.Null && ordered && !PayBlast(m.Gate, AvalancheMorningRules.BlastCostPerTrail))
            {
                AskAgain(trail, ref l);
                return false;
            }
            m_LoadBlasts++;
            Mod.Log.Info($"Hazard [load] {(cannon != Entity.Null ? "the cannon " + SkiLog.Ent(cannon) : "the patrol")} blasts \"{NameOf(trail)}\" with {m.LoadM:F1} m of snow in its " +
                         $"start zone{(ordered ? ", as the player ordered" : "")}: size {l.Size}");
            if (SkiAvalancheCloudSystem.Current != null)
                SkiAvalancheCloudSystem.Current.Mouth = MouthOf(cannon);
            m_OwnBlast = true;
            try
            {
                Bang(CloudPath(aimed.Slide));
                Slide(trail, aimed, hz, now, hits, lifts, 1.0, 0.0, capped);
            }
            finally
            {
                m_OwnBlast = false;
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
            if (!m_Armed || m_Disabled || !m_SeenOn || !m_High.TryGetValue(trail, out HighLoad l) || !SlopeLoadRules.Holds(l.State) || l.Path == null || !LargeOn ||
                PlayerClosedTrail(trail) || !m_Memo.TryGetValue(trail, out TrailMemo m))
                return false;
            if ((next != LoadHold.Ordered && next != LoadHold.Kept) || next == l.State)
            {
                why = $"{next} is not possible after {l.State}";
                return false;
            }
            if (next == LoadHold.Ordered)
            {
                HighLoad seen = l;
                if (!SizeNow(trail, m, ref l))
                {
                    RefreshLoads();
                    Published();
                    why = "the slope carries no large avalanche any more";
                    return false;
                }
                m_PathScanned = false;   // the copy of the city is as old as the simulation frame, and the player can build while the game is paused
                CountReach(trail, m, ref l);
                int cost = CostOf(m);
                bool more = SlopeLoadRules.MoreThanShown(l.Path.HasNew(seen.Path), l.Size, seen.Size, cost, m_Loads.Find(r => r.Trail == trail).Cost);
                if (more || !CanPayLoad(m))
                {
                    m_High[trail] = l;
                    RefreshLoads();
                    why = more ? "it reaches more or costs more than the hub showed" : "the city does not have the money";
                    return false;
                }
                l.Order = new LoadOrder<Reach>(l.Path, l.Size, cost);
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

        private static int CostOf(in TrailMemo m) => m.Cannon != Entity.Null ? AvalancheCannonRules.GasPerTrail : AvalancheMorningRules.BlastCostPerTrail;

        private bool CanPayLoad(in TrailMemo m) => m.Cannon != Entity.Null || CityHas(AvalancheMorningRules.BlastCostPerTrail);

        private void RefreshLoads()
        {
            if (m_High.Count == 0 && m_Loads.Count == 0)
                return;
            m_LoadsNew.Clear();
            foreach (KeyValuePair<Entity, HighLoad> kv in m_High)
                if (m_Memo.TryGetValue(kv.Key, out TrailMemo m) && m.Gate != Entity.Null && EntityManager.Exists(kv.Key) && (kv.Value.Path != null || kv.Value.State == LoadHold.Closed))
                {
                    HighLoad l = kv.Value;
                    bool blast = SlopeLoadRules.Holds(l.State), closed = l.State == LoadHold.Closed;
                    Reach p = closed ? null : l.Path;
                    m_LoadsNew.Add(new SnowLoad
                    {
                        Trail = kv.Key, Sign = m.Gate, Name = NameOf(kv.Key), State = l.State, Size = closed ? l.Want : l.Size, Buildings = p?.Buildings.Count ?? 0,
                        Roads = p?.Streets.Count ?? 0, Lifts = p?.Lifts.Count ?? 0, Trails = p?.Trails.Count ?? 0, Named = p?.Named ?? Array.Empty<Entity>(),
                        Cannon = blast && m.Cannon != Entity.Null, Cost = blast ? CostOf(m) : 0, CanPay = blast && CanPayLoad(m),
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
        private string LoadCounters() => $"snow load: start zones cleared {m_LoadsCleared}, large blasts {m_LoadBlasts} of {m_LoadTries} tries, high now {m_High.Count}, {CountCounters()}";

        /// <summary>The dev bridge's read, and with <paramref name="setM"/> from 0 on its write, of a trail's load as JSON. The next pass takes it on.
        /// <paramref name="count"/>: counts the way of a size 5 slide at once, with new copies of the city, for its time (countMs). The sliced counts have their own times.</summary>
        internal string DebugLoad(Entity trail, float setM, bool count)
        {
            if (!m_Memo.TryGetValue(trail, out TrailMemo m) || !EntityManager.TryGetComponent(trail, out SkiTrailLoad had))
                return "{\"any\":false}";
            if (count)
            {
                m_PathScanned = false;
                var probe = new HighLoad { Size = AvalancheSizeRules.Max };
                CountReach(trail, m, ref probe);
            }
            if (setM >= 0f)
            {
                SetLoad(trail, setM, m.Covered && setM >= SlopeLoadRules.HighM ? SkiTrailLoad.FlagSkipped : 0);   // else the next hour caps it
                EntityManager.TryGetComponent(trail, out had);   // perf-sync-ok: the dev bridge only
                m_LastHour = int.MinValue;
            }
            m_High.TryGetValue(trail, out HighLoad l);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{{\"any\":true,\"loadM\":{0:F2},\"hour\":{1},\"flags\":{2},\"high\":{3},\"state\":\"{4}\",\"size\":{5},\"buildings\":{6},\"roads\":{7},\"lifts\":{8},\"covered\":{9}," +
                "\"cannonOnly\":{10},\"chanceFactor\":{11:F2},\"cleared\":{12},\"blasts\":{13},\"trails\":{14},\"tries\":{15},\"counts\":{16},\"countMs\":{17:F3},\"countMaxMs\":{18:F3}," +
                "\"edges\":{19},\"cityBuildings\":{20},\"slicedCounts\":{21},\"slices\":{22},\"slicedMs\":{23:F3},\"sliceMaxMs\":{24:F3},\"parts\":\"{25}\",\"due\":{26}}}",
                had.LoadM, had.m_Hour, had.m_Flags, m_High.ContainsKey(trail) ? "true" : "false", l.State, l.Size, l.Path?.Buildings.Count ?? 0, l.Path?.Streets.Count ?? 0, l.Path?.Lifts.Count ?? 0, m.Covered ? "true" : "false",
                m.CannonOnly ? "true" : "false", m.Covered ? 0.0 : SlopeLoadRules.ChanceFactor(had.LoadM), m_LoadsCleared, m_LoadBlasts, l.Path?.Trails.Count ?? 0,
                m_LoadTries, m_LoadCounts, m_CountMs, m_CountMaxMs, m_CityEdges, m_CityBuildings, m_SlicedCounts, m_LastSlices, m_LastSlicedMs, m_SliceMaxMs, m_LastParts, CountsDue());
        }
    }
}
