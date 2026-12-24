// Junction sign gantries and lift-base status boards. The plan is the pure JunctionSignRules.Plan on
// the sign decision points; this partial stands it with the trail signs' never-saved idiom and keeps it current.
//   * Never saved, like every trail sign: the prefab's archetype minus Static, plus Stopped, InterpolatedTransform and LivePath (Spawn). A
//     load stands everything again from the trails and the lift census (OnGamePreload forgets the lists; ClearSystem destroys the props).
//   * Re-plan: in the same pass as the trail signs (TrailSignSystem.Replan). The input hash also reads the lift census (revision, line
//     chords) and JunctionSignSeam.NamesAvailable (and the lift names while names are on), so a lift edit or a Write Everywhere bind re-plans.
//     A gantry stands again only when its JunctionSignRules.Key changed; a board when its key changed. Everything else stays.
//   * A gantry stands at the mean ground height of its two posts (they sink 0.75 m: a fall up to MaxFallM across them keeps both feet in
//     the ground). The 60 s height check re-plans a gantry or a board whose ground moved more than HeightDriftM.
//   * The lamp is live and cheap: every LampCheckFrames frames (no re-plan, no burst running) each board's state is read (SkiLiftChargeSystem
//     row: complete, powered, area closed; SkiRiderSystem: Close lift, the ride for the last ride; SkiDaySystem: the night run; TimeSystem:
//     the hour) and JunctionSignRules.IsLampOpen decides. A change swaps the lamp prop (one delete, one stand). One [lamp] line per 60 s
//     of real time at most. The lamp stays lit from the day's last ride into night skiing (no dark gap), so the night run is read from the area score itself
//     (SkiResortAttractivenessSystem.TryGetAreaScore, known and not held; the ski-day pass memory lagged while the score was unknown),
//     else from the pass memory, and latched for NightLatchFrames after it was last seen; while it is unknown the board prints no last
//     ride (the lamp uses the day close).
//   * Write Everywhere (Integrations/WriteEverywhereIntegration.cs): JunctionSignSeam.NamesAvailable is true only once WE took our
//     layouts. False = no gantry at all (GantriesOn: the trail signposts stay, no stub blades) and the plain board. True = name
//     blades and the WE board; the formulas read TryGetBladeText / TryGetBoardRows (TextRevision moves when any of it changed). Names on, the
//     input hash also reads every trail name and the hub's lift names (a rename re-stands that gantry: WE's blade text is frozen per entity),
//     and the lamp check keeps each board's printed rows (status, wait, last ride) as finished strings. WE polls the board rows itself.
//   * Prefabs: JunctionSignRules.AllPrefabs, resolved with the trail sign set (one [prefab] line names the missing ones). No gantry prefab: no
//     gantry is planned and the trail signposts stand; no board prefab: no board. A missing blade or plate prefab skips that prop only.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Simulation;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem
    {
        private const int LampCheckFrames = 64;
        private const uint NightLatchFrames = 65536;   // 6 game hours (262,144 frames a day)
        private const double LampLogS = 60.0;

        /// <summary>The data for one blade: what it names (a trail or a lift's base station), the name when names are on, its arrow.</summary>
        public struct BladeText
        {
            public RowKind Kind;
            public Entity Target;
            public string Name;
            public BladeSide Side;
            /// <summary>The trail showed closed when the blade stood (the live layer re-stands the gantry on a change): "(Closed)".</summary>
            public bool Closed;
        }

        /// <summary>The data for one lift-base board: the lift (its base station), its name when names are on, the lamp state, the
        /// service (Close lift), the last ride minute (minutes after midnight, -1 unknown) and the line shown (JunctionSignRules.LineShown).
        /// With names on, the three printed rows are kept here as finished strings (BoardTexts), so a Write Everywhere formula only reads a
        /// field: nothing is formatted or allocated per WE call.</summary>
        public struct BoardRows
        {
            public Entity Lift;
            public string Name;
            public bool Open;
            public LiftServiceState Service;
            public int LastRideMin;
            public int LineShown;   // people in line, -1 none shown, 0 no line
            public bool TwelveHour;
            public string StatusText, WaitText, LastRideText;
        }

        private sealed class GantryStanding
        {
            public GantryPlan Plan;
            public bool Seen, Stood;
            public float Y;
            public readonly List<Entity> Parts = new List<Entity>();
        }

        private sealed class BoardStanding
        {
            public ulong Key;
            public BoardPlan Plan;
            public Entity Top;
            public bool Seen, Stood, LampOpen;
            public float Y;
            public Entity Board, Lamp;
        }

        private LiftCensusSystem m_Census;
        private SkiLiftChargeSystem m_Charge;
        private SkiRiderSystem m_Riders;
        private SkiDaySystem m_SkiDays;
        private TimeSystem m_Time;
        private NameSystem m_Names;
        private SkiResortStatsSystem m_Stats;
        private SkiResortAttractivenessSystem m_Attract;
        private SimulationSystem m_Simulation;
        /// <summary>The frame each area's night run was last seen open (NightOf's latch).</summary>
        private readonly Dictionary<Entity, uint> m_NightSeen = new Dictionary<Entity, uint>();

        /// <summary>Names on: the hub's lift name and capacity per base station (SkiResortStatsSystem rows; RefreshStatsLifts).</summary>
        private readonly Dictionary<Entity, (string Name, float Capacity)> m_StatsLifts = new Dictionary<Entity, (string, float)>();

        // the applied plan (the worker's job objects, swapped in by ApplyPlan)
        private SignPlanOut m_PlanOut = new SignPlanOut();
        private JunctionPlanOut m_Junctions = new JunctionPlanOut();
        private readonly List<float4> m_Lines = new List<float4>();   // the input hash's scratch
        private readonly List<SignLift> m_Lifts = new List<SignLift>();
        private readonly List<Entity> m_LiftBases = new List<Entity>(), m_LiftTops = new List<Entity>();
        private readonly Dictionary<Entity, int> m_StationIndex = new Dictionary<Entity, int>();
        private readonly Dictionary<ulong, GantryStanding> m_Gantries = new Dictionary<ulong, GantryStanding>();
        private readonly Dictionary<Entity, BoardStanding> m_Boards = new Dictionary<Entity, BoardStanding>();
        private readonly List<ulong> m_GantryQueue = new List<ulong>();
        private readonly List<Entity> m_BoardQueue = new List<Entity>();
        private readonly Dictionary<Entity, BladeText> m_BladeText = new Dictionary<Entity, BladeText>();
        private readonly Dictionary<Entity, BoardRows> m_BoardRows = new Dictionary<Entity, BoardRows>();
        private readonly List<SignPart> m_Parts = new List<SignPart>();
        private int m_LampFrame, m_LampSwaps, m_LampOpened, m_LampClosed;
        private double m_LampLogAt;
        private long m_LampMaxTicks;

        /// <summary>Gantries and boards standing now (dev / bridge).</summary>
        public int GantryCount { get; private set; }
        public int BoardCount { get; private set; }

        /// <summary>Moves whenever a blade's or a board's data changed (a re-stand, a lamp or service change).</summary>
        public int TextRevision { get; private set; }

        /// <summary>The blade's target and name. False for an entity that is not one of our standing blades.</summary>
        public bool TryGetBladeText(Entity blade, out BladeText text) => m_BladeText.TryGetValue(blade, out text);

        /// <summary>The board's rows. False for an entity that is not one of our standing boards.</summary>
        public bool TryGetBoardRows(Entity board, out BoardRows rows) => m_BoardRows.TryGetValue(board, out rows);

        private bool JunctionBusy => m_GantryQueue.Count > 0 || m_BoardQueue.Count > 0;

        private void ResetJunctions()
        {
            m_Gantries.Clear();
            m_Boards.Clear();
            m_GantryQueue.Clear();
            m_BoardQueue.Clear();
            m_BladeText.Clear();
            m_BoardRows.Clear();
            m_StationIndex.Clear();
            m_NightSeen.Clear();
            GantryCount = BoardCount = 0;
            m_LampFrame = m_LampSwaps = m_LampOpened = m_LampClosed = 0;
            m_LampLogAt = 0;
            m_LampMaxTicks = 0;
            TextRevision++;
        }

        private void JunctionSystems()
        {
            if (m_Census == null)
                m_Census = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_Charge == null)
                m_Charge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            if (m_Riders == null)
                m_Riders = World.GetExistingSystemManaged<SkiRiderSystem>();
            if (m_SkiDays == null)
                m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            if (m_Names == null)
                m_Names = World.GetOrCreateSystemManaged<NameSystem>();
            if (m_Stats == null)
                m_Stats = World.GetExistingSystemManaged<SkiResortStatsSystem>();
            if (m_Attract == null)
                m_Attract = World.GetExistingSystemManaged<SkiResortAttractivenessSystem>();
            if (m_Simulation == null)
                m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
        }

        /// <summary>The stats system's lift rows by base station (the hub's names: custom, "A → B" on a shared base, else "Lift N").</summary>
        private void RefreshStatsLifts()
        {
            m_StatsLifts.Clear();
            if (m_Stats == null)
                return;
            int n = m_Stats.LiftCount;
            for (int i = 0; i < n; i++)
            {
                LiftStats l = m_Stats.GetLift(i);
                if (l.HasBase && l.Entity != Entity.Null && !m_StatsLifts.ContainsKey(l.Entity))
                    m_StatsLifts[l.Entity] = (l.Name, l.CapacityPerHour);
            }
        }

        /// <summary>The lift's name on a sign: the hub's name (RefreshStatsLifts), else the stations' custom name, else the plain word
        /// (SkiResort.Sign.LIFT). Never empty, so a name blade is never blank.</summary>
        private string SignLiftName(Entity baseStation, Entity top)
        {
            if (baseStation != Entity.Null && m_StatsLifts.TryGetValue(baseStation, out (string Name, float Capacity) s) && !string.IsNullOrEmpty(s.Name))
                return s.Name;
            return LiftName(baseStation, top) ?? SignText("SkiResort.Sign.LIFT", "Lift");
        }

        /// <summary>A player string from the ACTIVE dictionary (NameSystem.cs:250 precedent), English when missing.</summary>
        private static string SignText(string key, string english)
        {
            var dictionary = Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary;
            return dictionary != null && dictionary.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value) ? value : english;
        }

        /// <summary>The game's clock setting (Options: 12 or 24 hours), as the hub's last-ride line reads it.</summary>
        private static bool TwelveHourClock() =>
            Game.Settings.SharedSettings.instance?.userInterface?.timeFormat == Game.Settings.InterfaceSettings.TimeFormat.TwelveHours;

        /// <summary>The board's printed rows from its state (names on only): Open / Closing / Closed, the line, the last ride.</summary>
        private static void BoardTexts(ref BoardRows rows)
        {
            rows.StatusText = rows.Service == LiftServiceState.Closing ? SignText("SkiResort.Sign.STATUS[Closing]", "Closing")
                            : rows.Open ? SignText("SkiResort.Sign.STATUS[Open]", "Open")
                            : SignText("SkiResort.Sign.STATUS[Closed]", "Closed");
            rows.WaitText = rows.LineShown < 0 ? ""
                          : rows.LineShown == 0 ? SignText("SkiResort.Sign.LINE[None]", "No line")
                          : SignText("SkiResort.Sign.LINE", "{N} in line").Replace("{N}", rows.LineShown.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string clock = JunctionSignRules.ClockText(rows.LastRideMin, rows.TwelveHour);
            rows.LastRideText = clock == null ? "" : SignText("SkiResort.Sign.LAST_RIDE", "Last ride {TIME}").Replace("{TIME}", clock);
        }

        /// <summary>The line shown on a board (names on only): the hub's count (in line + held), stepped (JunctionSignRules.LineShown).</summary>
        private int BoardWait(Entity baseStation, bool open, int shownBefore)
        {
            if (!open || m_Riders == null || !m_StatsLifts.TryGetValue(baseStation, out (string Name, float Capacity) s))
                return -1;
            m_Riders.DayCounts(baseStation, out int standing, out int _, out int _, out int _);
            int line = standing + m_Riders.RidersOf(baseStation, CustodyState.Holding);
            return JunctionSignRules.LineShown(true, line, shownBefore);
        }

        // ---------------------------------------------------------------------------------------------------------------- inputs

        /// <summary>The lift side of the input hash: the census revision, the line chords (a tower move), the names seam and, while names
        /// are on, the lift names.</summary>
        private void HashJunctionInputs(Action<uint> u)
        {
            JunctionSystems();
            bool names = JunctionSignSeam.NamesAvailable;
            u(names ? 1u : 0u);
            if (m_Census == null || !m_Census.IsArmed)
                return;
            u((uint)m_Census.Revision);
            m_Census.CopyLineChords(m_Lines);
            u((uint)m_Lines.Count);
            foreach (float4 l in m_Lines)
                u(math.hash(math.round(l)));
            if (!names)
                return;
            RefreshStatsLifts();
            IReadOnlyList<LiftCensus.Row> rows = m_Census.CensusRows;
            for (int i = 0; i < rows.Count; i++)
            {
                string n = SignLiftName(LiftCensusSystem.Ent(rows[i].Base), LiftCensusSystem.Ent(rows[i].Top));
                u(n == null ? 0u : (uint)n.GetHashCode());
            }
        }

        /// <summary>The lift's custom name: its base station's, else its top's; null when neither is named.</summary>
        private string LiftName(Entity baseStation, Entity top)
        {
            if (m_Names == null)
                return null;
            if (baseStation != Entity.Null && EntityManager.Exists(baseStation) && m_Names.TryGetCustomName(baseStation, out string b) && !string.IsNullOrEmpty(b))
                return b;
            if (top != Entity.Null && EntityManager.Exists(top) && m_Names.TryGetCustomName(top, out string t) && !string.IsNullOrEmpty(t))
                return t;
            return null;
        }

        /// <summary>The census rows as the sign rules read them (index-aligned with the job's LiftBases / LiftTops) and the line chords, into
        /// the plan job.</summary>
        private void CollectLifts(PlanJob job)
        {
            bool names = job.Input.Names;
            m_StationIndex.Clear();
            if (m_Census == null || !m_Census.IsArmed)
                return;
            m_Census.CopyLineChords(job.Input.Lines);
            for (int i = 0; i < m_Census.StationCount; i++)
                m_StationIndex[m_Census.StationEntityAt(i)] = i;
            if (names)
                RefreshStatsLifts();
            IReadOnlyList<LiftCensus.Row> rows = m_Census.CensusRows;
            for (int i = 0; i < rows.Count; i++)
            {
                LiftCensus.Row row = rows[i];
                Entity b = LiftCensusSystem.Ent(row.Base), t = LiftCensusSystem.Ent(row.Top);
                var lift = new SignLift { Complete = row.State == LiftCensus.State.Complete, Name = names ? SignLiftName(b, t) : null };
                if (!row.Base.IsNull && m_StationIndex.TryGetValue(b, out int si))
                {
                    LiftCensus.Station st = m_Census.StationAt(si);
                    if (math.all(math.isfinite(st.Position)))
                    {
                        lift.HasBase = true;
                        lift.Base = st.Position.xz;
                        lift.Axis = st.Axis;
                    }
                }
                job.Input.Lifts.Add(lift);
                job.LiftBases.Add(b);
                job.LiftTops.Add(t);
            }
        }

        /// <summary>Diffs the planned gantries and boards against the standing ones: unchanged keys stay, the rest is queued. Returns the
        /// gantries and boards queued and removed.</summary>
        private void RestandJunctions(PlanJob job, out int queued, out int gone)
        {
            queued = gone = 0;
            foreach (GantryStanding st in m_Gantries.Values)
                st.Seen = false;
            for (int gi = 0; gi < m_Junctions.Gantries.Count; gi++)
            {
                GantryPlan g = m_Junctions.Gantries[gi];
                ulong key = job.GantryKeys[gi];   // computed on the worker
                if (m_Gantries.TryGetValue(key, out GantryStanding st))
                {
                    st.Seen = true;
                    continue;
                }
                m_Gantries[key] = new GantryStanding { Plan = g, Seen = true };
                m_GantryQueue.Add(key);
                queued++;
            }
            var goneKeys = new List<ulong>();
            foreach (KeyValuePair<ulong, GantryStanding> kv in m_Gantries)
                if (!kv.Value.Seen)
                    goneKeys.Add(kv.Key);
            foreach (ulong k in goneKeys)
            {
                UnstandGantry(m_Gantries[k]);
                m_Gantries.Remove(k);
                m_GantryQueue.Remove(k);
                gone++;
            }

            foreach (BoardStanding st in m_Boards.Values)
                st.Seen = false;
            for (int bi = 0; bi < m_Junctions.Boards.Count; bi++)
            {
                BoardPlan b = m_Junctions.Boards[bi];
                Entity baseStation = m_LiftBases[b.Lift];
                ulong key = job.BoardKeys[bi];   // computed on the worker
                if (m_Boards.TryGetValue(baseStation, out BoardStanding st))
                {
                    st.Seen = true;
                    if (st.Key == key)
                        continue;
                    UnstandBoard(st);
                    gone++;
                }
                m_Boards[baseStation] = new BoardStanding { Key = key, Plan = b, Top = m_LiftTops[b.Lift], Seen = true };
                if (!m_BoardQueue.Contains(baseStation))
                    m_BoardQueue.Add(baseStation);
                queued++;
            }
            var goneBases = new List<Entity>();
            foreach (KeyValuePair<Entity, BoardStanding> kv in m_Boards)
                if (!kv.Value.Seen)
                    goneBases.Add(kv.Key);
            foreach (Entity b in goneBases)
            {
                UnstandBoard(m_Boards[b]);
                m_Boards.Remove(b);
                m_BoardQueue.Remove(b);
                gone++;
            }
        }

        private void UnstandGantry(GantryStanding st)
        {
            foreach (Entity e in st.Parts)
                m_BladeText.Remove(e);
            m_Deletes.AddRange(st.Parts);
            if (st.Stood)
                GantryCount = Math.Max(0, GantryCount - 1);
            st.Parts.Clear();
            st.Stood = false;
            TextRevision++;
        }

        private void UnstandBoard(BoardStanding st)
        {
            if (st.Board != Entity.Null)
            {
                m_BoardRows.Remove(st.Board);
                m_Deletes.Add(st.Board);
            }
            if (st.Lamp != Entity.Null)
                m_Deletes.Add(st.Lamp);
            if (st.Stood)
                BoardCount = Math.Max(0, BoardCount - 1);
            st.Board = st.Lamp = Entity.Null;
            st.Stood = false;
            TextRevision++;
        }

        // ---------------------------------------------------------------------------------------------------------------- stand

        /// <summary>Stands queued gantries and boards within the frame's budget (a gantry's parts count; one gantry may overrun it).</summary>
        private void DrainJunctions(ref TerrainHeightData heights, int budget)
        {
            while (budget > 0 && m_GantryQueue.Count > 0)
            {
                ulong key = m_GantryQueue[0];
                m_GantryQueue.RemoveAt(0);
                if (m_Gantries.TryGetValue(key, out GantryStanding st) && !st.Stood)
                    budget -= StandGantry(st, ref heights);
            }
            while (budget > 0 && m_BoardQueue.Count > 0)
            {
                Entity b = m_BoardQueue[0];
                m_BoardQueue.RemoveAt(0);
                if (m_Boards.TryGetValue(b, out BoardStanding st) && !st.Stood)
                    budget -= StandBoard(b, st, ref heights);
            }
        }

        private int StandGantry(GantryStanding st, ref TerrainHeightData heights)
        {
            JunctionSignRules.Posts(st.Plan, out float2 a, out float2 b);
            st.Y = 0.5f * (Sample(ref heights, a) + Sample(ref heights, b));
            m_Parts.Clear();
            JunctionSignRules.Parts(st.Plan, st.Y, m_Parts, SashPredicate());   // the sashes over closed trails' blades
            int made = 0;
            foreach (SignPart p in m_Parts)
            {
                if (!m_PrefabByName.TryGetValue(p.Prefab, out PrefabInfo info))
                {
                    m_BurstSkipped++;
                    continue;
                }
                Entity e = Spawn(info, p.Pos, p.Rot, SeedAt(p.Pos, (int)p.Role, p.Variation, p.Variations));
                st.Parts.Add(e);
                made++;
                if (p.Role == SignPartRole.Blade)
                {
                    List<BladeRow> face = p.Back ? st.Plan.Back : st.Plan.Front;
                    if (p.Row >= 0 && p.Row < face.Count)
                    {
                        BladeRow r = face[p.Row];
                        List<Entity> targets = r.Kind == RowKind.Trail ? m_PlanEntities : r.Kind == RowKind.Lodge ? m_LodgeEntities : m_LiftBases;
                        Entity target = r.Target >= 0 && r.Target < targets.Count ? targets[r.Target] : Entity.Null;
                        m_BladeText[e] = new BladeText { Kind = r.Kind, Target = target, Name = r.Name, Side = r.Side, Closed = RowTrailClosed(r) };
                    }
                }
            }
            st.Stood = true;
            GantryCount++;
            StandingCount += made;
            m_BurstCreated += made;
            TextRevision++;
            return Math.Max(1, made);
        }

        private int StandBoard(Entity baseStation, BoardStanding st, ref TerrainHeightData heights)
        {
            float2 lat = JunctionSignRules.LateralOf(st.Plan.Yaw) * JunctionSignRules.BoardPost;
            st.Y = 0.5f * (Sample(ref heights, st.Plan.Pos + lat) + Sample(ref heights, st.Plan.Pos - lat));
            SignPart board = JunctionSignRules.BoardPart(st.Plan, st.Y);
            if (!m_PrefabByName.TryGetValue(board.Prefab, out PrefabInfo info))
            {
                m_BurstSkipped++;
                st.Stood = true;   // nothing to stand: the plan stays, the next prefab resolve (a load) tries again
                return 1;
            }
            st.Board = Spawn(info, board.Pos, board.Rot, SeedAt(board.Pos, (int)board.Role, -1, 0));
            st.LampOpen = LampStateOf(baseStation, st.Top, out LiftServiceState service, out int lastRide);
            st.Lamp = StandLamp(st);
            st.Stood = true;
            BoardCount++;
            int made = st.Lamp != Entity.Null ? 2 : 1;
            StandingCount += made;
            m_BurstCreated += made;
            var rows = new BoardRows
            {
                Lift = baseStation, Name = st.Plan.Names ? m_Lifts[st.Plan.Lift].Name : null, Open = st.LampOpen, Service = service, LastRideMin = lastRide,
                LineShown = -1,
            };
            if (st.Plan.Names)
            {
                // The Write Everywhere rows, finished here and on each change (CheckLamps)
                rows.LineShown = BoardWait(baseStation, st.LampOpen, -1);
                rows.TwelveHour = TwelveHourClock();
                BoardTexts(ref rows);
            }
            m_BoardRows[st.Board] = rows;
            TextRevision++;
            return made;
        }

        private Entity StandLamp(BoardStanding st)
        {
            SignPart lamp = JunctionSignRules.LampPart(st.Plan, st.Y, st.LampOpen);
            if (!m_PrefabByName.TryGetValue(lamp.Prefab, out PrefabInfo info))
            {
                m_BurstSkipped++;
                return Entity.Null;
            }
            return Spawn(info, lamp.Pos, lamp.Rot, SeedAt(lamp.Pos, (int)lamp.Role, -1, 0));
        }

        /// <summary>One never-saved prop (the trail sign archetype changes, TrailSignSystem.Stand). With the sign archetype (made once per
        /// load) it is one structural change; the old path (five) stays for a prefab whose archetype could not be made.</summary>
        private Entity Spawn(PrefabInfo info, float3 pos, quaternion rot, ushort seed)
        {
            Entity prop;
            bool made = info.SignArchetype.Valid;
            if (made)
                m_OneOpSpawns++;
            else
                m_FiveOpSpawns++;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(made ? info.SignArchetype : info.Archetype, one);
                prop = one[0];
            }
            var transform = new Transform(pos, rot);
            if (!made)
            {
                EntityManager.RemoveComponent<Static>(prop);
                EntityManager.AddComponent<Stopped>(prop);
                EntityManager.AddComponent<InterpolatedTransform>(prop);
                EntityManager.AddComponent<LivePath>(prop);
            }
            EntityManager.SetComponentData(prop, new PrefabRef(info.Prefab));
            EntityManager.SetComponentData(prop, transform);
            EntityManager.SetComponentData(prop, new InterpolatedTransform(transform));
            if (EntityManager.HasComponent<PseudoRandomSeed>(prop))
                EntityManager.SetComponentData(prop, new PseudoRandomSeed(seed));
            return prop;
        }

        /// <summary>A part's seed: stable for its place; for a colored prefab the first seed whose color pick is the wanted row (SeedOf).</summary>
        private static ushort SeedAt(float3 pos, int salt, int variation, int variations)
        {
            uint h = math.hash(new int4((int)math.round(pos.x * 100f), (int)math.round(pos.y * 100f), (int)math.round(pos.z * 100f), salt + 16));
            ushort seed = (ushort)math.max(1u, h & 0xFFFFu);
            if (variation < 0 || variations <= 1)
                return seed;
            for (int k = 0; k < SeedTries; k++)
            {
                ushort s = (ushort)math.max(1u, (h + (uint)k * 40503u) & 0xFFFFu);
                if (SkiCarrierRules.GearColorIndex(s, variations) == variation)
                    return s;
            }
            return seed;
        }

        private static float Sample(ref TerrainHeightData heights, float2 p) => TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y));

        // ---------------------------------------------------------------------------------------------------------------- the lamp

        /// <summary>The lamp of one lift (JunctionSignRules.IsLampOpen) and its service and last ride (the board rows).</summary>
        private bool LampStateOf(Entity baseStation, Entity top, out LiftServiceState service, out int lastRideMin)
        {
            JunctionSystems();
            service = LiftServiceState.Open;
            lastRideMin = -1;
            bool complete = true, powered = true, areaClosed = false, seasonClosed = false, nightElsewhere = false;
            Entity sign = Entity.Null;
            if (m_Charge != null && m_Charge.TryGetLift(baseStation, top, out SkiLiftChargeSystem.LiftCharge charge))
            {
                complete = charge.State == LiftCensus.State.Complete;
                powered = charge.Powered;
                areaClosed = charge.Closed;
                seasonClosed = charge.SeasonClosed;
                nightElsewhere = charge.NightElsewhere;
                sign = charge.Sign;
            }
            bool playerClosed = false;
            uint ride = 0u;
            if (m_Riders != null)
            {
                playerClosed = m_Riders.IsLiftClosedForRiders(baseStation, top) || m_Riders.IsDarkClosed(baseStation);   // + top blocked, destroyed
                service = m_Riders.ServiceOf(baseStation);
                ride = m_Riders.RideFramesAtBase(baseStation);
            }
            bool known = NightOf(sign, out bool night) || nightElsewhere;
            night |= nightElsewhere;
            m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            Daylight sun = m_Daylight.Today;
            double dayClose = DaylightRules.DayCloseHour(sun), close = SkiDayRules.CloseHourOf(night, dayClose);
            bool unlit = m_Riders != null && m_Riders.IsTopUnlit(baseStation);
            int lampMin = DaylightRules.LastBoardMinute(ride > 0u ? SkiLiftDayRules.LastRideMinute(close, ride) : (int)math.floor(close * 60.0), unlit, night, dayClose);
            // no "Last ride" row while the night run is unknown, nor off-season, nor on a lift that cannot run (no "Last ride"
            // under "Closed" in July); the sign posts the hub's quarter hour, the lamp keeps the exact minute
            lastRideMin = known && !seasonClosed && !areaClosed && complete && powered && lampMin >= 0 ? SkiLiftDayRules.PostedMinute(lampMin) : -1;
            double hour = m_Time != null ? SkiDayRules.HourOf(m_Time.normalizedTime) : 12.0;
            return JunctionSignRules.IsLampOpen(complete, powered, playerClosed, areaClosed, hour, unlit ? DaylightRules.DayOpenHour(sun) : SkiDayRules.LiftsOpenHour, lampMin);
        }

        private SkiDaylightSystem m_Daylight;   // resolved lazily

        /// <summary>Whether the area runs a night session; false when it is not known yet (then night is false). The
        /// area score first (known, not held), else the ski-day pass memory; a night seen within NightLatchFrames stays night (the lamp
        /// and the last ride do not drop to the day close between the day's last ride and the night session).</summary>
        private bool NightOf(Entity sign, out bool night)
        {
            night = false;
            if (sign == Entity.Null)
                return false;
            bool known = false;
            if (m_Attract != null && m_Attract.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) && !v.WriteHeld)
            {
                known = true;
                night = v.Result.NightRunsCounted > 0;
            }
            else if (m_SkiDays != null && m_SkiDays.TryNightRunOpen(sign, out bool remembered))
            {
                known = true;
                night = remembered;
            }
            uint now = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            if (night)
                m_NightSeen[sign] = now;
            else if (m_NightSeen.TryGetValue(sign, out uint at) && now - at < NightLatchFrames)
            {
                night = true;
                known = true;
            }
            return known;
        }

        /// <summary>Every LampCheckFrames frames: each standing board's lamp against the lift's state; a change swaps the lamp prop.</summary>
        private void CheckLamps()
        {
            if (++m_LampFrame % LampCheckFrames != 0 || m_Boards.Count == 0)
                return;
            long start = Stopwatch.GetTimestamp();
            int swaps = 0;
            bool names = JunctionSignSeam.NamesAvailable;
            bool twelve = names && TwelveHourClock();
            if (names)
                RefreshStatsLifts();
            foreach (KeyValuePair<Entity, BoardStanding> kv in m_Boards)
            {
                BoardStanding st = kv.Value;
                if (!st.Stood || st.Board == Entity.Null)
                    continue;
                bool open = LampStateOf(kv.Key, st.Top, out LiftServiceState service, out int lastRide);
                if (m_BoardRows.TryGetValue(st.Board, out BoardRows rows))
                {
                    // The wait and the clock setting only matter for the printed rows (a board planned with names)
                    bool printed = names && st.Plan.Names;
                    int wait = printed ? BoardWait(kv.Key, open, rows.LineShown) : -1;
                    bool clock = printed && twelve;
                    if (rows.Open != open || rows.Service != service || rows.LastRideMin != lastRide || rows.LineShown != wait || rows.TwelveHour != clock)
                    {
                        rows.Open = open;
                        rows.Service = service;
                        rows.LastRideMin = lastRide;
                        rows.LineShown = wait;
                        rows.TwelveHour = clock;
                        if (printed)
                            BoardTexts(ref rows);
                        m_BoardRows[st.Board] = rows;
                        TextRevision++;
                    }
                }
                if (open == st.LampOpen)
                    continue;
                if (st.Lamp != Entity.Null && EntityManager.Exists(st.Lamp) && !EntityManager.HasComponent<Deleted>(st.Lamp))
                {
                    EntityManager.AddComponent<Deleted>(st.Lamp);
                    StandingCount = Math.Max(0, StandingCount - 1);
                }
                st.LampOpen = open;
                st.Lamp = StandLamp(st);
                if (st.Lamp != Entity.Null)
                    StandingCount++;
                swaps++;
                if (open)
                    m_LampOpened++;
                else
                    m_LampClosed++;
            }
            if (swaps == 0)
                return;
            m_LampSwaps += swaps;
            m_LampMaxTicks = Math.Max(m_LampMaxTicks, Stopwatch.GetTimestamp() - start);
            double now = m_Clock.Elapsed.TotalSeconds;
            if (now < m_LampLogAt)
                return;
            m_LampLogAt = now + LampLogS;
            Mod.Log.Info($"TrailSigns [lamp]: {m_LampSwaps} lamp swap(s) since the last line ({m_LampOpened} to open, {m_LampClosed} to closed) on " +
                         $"{m_Boards.Count} board(s); worst pass {SkiFrameCost.TicksMs(m_LampMaxTicks):F3} ms");
            m_LampSwaps = m_LampOpened = m_LampClosed = 0;
            m_LampMaxTicks = 0;
        }

        // ---------------------------------------------------------------------------------------------------------------- terrain

        /// <summary>Gantries and boards off the ground by more than HeightDriftM: removed and planned again at the next check.</summary>
        private int CheckJunctionHeights(ref TerrainHeightData heights)
        {
            int moved = 0;
            var stale = new List<ulong>();
            foreach (KeyValuePair<ulong, GantryStanding> kv in m_Gantries)
            {
                if (!kv.Value.Stood)
                    continue;
                JunctionSignRules.Posts(kv.Value.Plan, out float2 a, out float2 b);
                if (math.abs(0.5f * (Sample(ref heights, a) + Sample(ref heights, b)) - kv.Value.Y) > HeightDriftM)
                    stale.Add(kv.Key);
            }
            foreach (ulong k in stale)
            {
                UnstandGantry(m_Gantries[k]);
                m_Gantries.Remove(k);
                moved++;
            }
            var staleBoards = new List<Entity>();
            foreach (KeyValuePair<Entity, BoardStanding> kv in m_Boards)
            {
                BoardStanding st = kv.Value;
                if (!st.Stood || st.Board == Entity.Null)
                    continue;
                float2 lat = JunctionSignRules.LateralOf(st.Plan.Yaw) * JunctionSignRules.BoardPost;
                if (math.abs(0.5f * (Sample(ref heights, st.Plan.Pos + lat) + Sample(ref heights, st.Plan.Pos - lat)) - st.Y) > HeightDriftM)
                    staleBoards.Add(kv.Key);
            }
            foreach (Entity b in staleBoards)
            {
                UnstandBoard(m_Boards[b]);
                m_Boards.Remove(b);
                moved++;
            }
            return moved;
        }
    }
}
