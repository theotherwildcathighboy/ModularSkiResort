// What the hub, the coverage colors and the driving snowcats read from SkiOperationsSystem (main thread, nothing here changes the city).
// Revision moves whenever an answer about grooming can have changed; the pump numbers move with every pass of TrailSnowSystem.
// Engine notes: EngineNotes/SkiOperationsSystem.md, "Readers"

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiOperationsSystem
    {
        /// <summary>One trail's grooming.</summary>
        internal struct GroomAnswer
        {
            public bool Limited;         // a shed is needed for it now (false: the grace, a cat track, a natural trail)
            public float Share;          // the part groomed on each of its nights (0 = no groomer free)
            public int IntervalDays;     // 1, 2, 4; 0 = never
            public bool Tonight;         // its turn tonight
        }

        /// <summary>One ski area's sheds and pump houses.</summary>
        internal struct AreaAnswer
        {
            public int Sheds, Groomers, PumpHouses, Pumps;         // the working ones
            public int ShedsOff, PumpHousesOff;                    // switched off or without power (not the ones the resort closed)
            public float GroomNeedHa, GroomDoneHa;                 // per night, a trail that skips nights counted at its share of nights
            public float TonightHa;                                // what the groomers do tonight
            public int TonightTrails, TonightMissed;               // tonight's trails groomed in full, and the others whose turn it is
            public float PumpCapacityHa, PumpWantHa, PumpFedHa;    // at the last pass (0 during the grace: nothing is measured then)
            public float PumpAirC;                                 // the air the pumps work in (NaN = no gun trail; 0 during the grace)
        }

        /// <summary>One night's tours of a ski area. GroomStop.Trail, GroomLeg.Trail and GroomTour.Shed index these lists.</summary>
        internal sealed class NightTours
        {
            public int Night;
            public List<GroomTour> Tours;
            public List<Entity> Trails;
            public List<Entity> Sheds;
        }

        /// <summary>The time a frame spends on the coverage colors (ms), and how often their facts are read again (frames).</summary>
        private const double LookBudgetMs = 0.3;
        private const int LookPollFrames = 16;

        private readonly Dictionary<Entity, CoverageLook> m_Look = new Dictionary<Entity, CoverageLook>();
        private (int2 cell, Entity selected, bool shed, bool known) m_LookOf;   // what m_Look shows
        private (int2 cell, Entity selected, bool shed, bool known) m_LookNext;  // what the search below looks for
        private IEnumerator<int> m_LookSteps;
        private CoverageLook[] m_LookFound;
        private Area m_LookArea;
        private int m_LookPoll;

        /// <summary>++ when the coverage colors changed.</summary>
        internal int LookVersion { get; private set; }

        /// <summary>++ when a plan, the season's rule or a load changed what a trail gets.</summary>
        internal int Revision { get; private set; }

        /// <summary>Grooming needs a shed and snowmaking a pump house in this ski area now (Entity.Null: the trails without one).</summary>
        internal bool InForceFor(Entity gate) => InForce && ForceOf(gate);

        /// <summary>... for a trail: by the area it was read into, else by its sign.</summary>
        private bool InForceForTrail(Entity trail) =>
            InForce && ForceOf(m_Facts.TryGetValue(trail, out TrailFacts t) ? t.Area.Gate : m_Seasons.AreaOf(trail));

        /// <summary>... in some ski area.</summary>
        internal bool InForce
        {
            get
            {
                if (m_Game && !m_Disabled && !m_SeasonRead)
                    ReadSeason(store: false);   // asked before the first simulation frame of a load (a paused city)
                return m_InForce && !m_Disabled;
            }
        }

        /// <summary>An older city whose ski area is in its free season: the hub's notice.</summary>
        internal bool InGraceFor(Entity gate) => m_Game && !m_Disabled && !InForceFor(gate);

        /// <summary>The trail gets a machine of its own (SkiGroomerSystem): always without the limits and on a cat track, else when a groomer
        /// gets to it but has no way there over the snow. The others are driven by the snowcats of the sheds (TryNightInput). A trail that
        /// no plan holds yet waits: Revision moves with its plan.</summary>
        internal bool GetsMachine(Entity trail, bool catTrack) =>
            catTrack || !InForceForTrail(trail) ||
            (m_Rated && m_Facts.TryGetValue(trail, out TrailFacts t) && t.Index >= 0 && t.Area.Plan != null && t.Area.Plan.Share[t.Index] > 0f &&
             !t.Area.Routed[t.Index]);

        /// <summary>One standing shed.</summary>
        internal struct ShedAnswer
        {
            public Entity Building, Gate;
            public Game.Objects.Transform At;
            public int Groomers;
        }

        /// <summary>The standing sheds (also during the grace), and a number that moves with them. Reads the buildings again: poll it, do not
        /// call it every frame.</summary>
        internal int Sheds(List<ShedAnswer> into)
        {
            into.Clear();
            if (!m_Game || m_Disabled)
                return m_UnitVersion;
            try
            {
                ReadBuildings();
            }
            catch (Exception ex)
            {
                Fail(ex);
                return m_UnitVersion;
            }
            foreach (Unit u in m_Units)
                if (u.Shed)
                    into.Add(new ShedAnswer { Building = u.Building, Gate = u.Gate, At = u.At, Groomers = u.Count });
            return m_UnitVersion;
        }

        /// <summary>One placed shed or pump house, for the hub's rows and the Buildings cost.</summary>
        internal struct UnitAnswer
        {
            public Entity Building, Gate;
            public bool Shed, On, Destroyed;
            public bool Resting;          // closed by the resort off-season
            public int Count;
        }

        /// <summary>Every placed shed and pump house, the destroyed ones too (also during the grace). Reads the buildings again: poll it.</summary>
        internal int Units(List<UnitAnswer> into)
        {
            into.Clear();
            if (!m_Game || m_Disabled)
                return m_UnitVersion;
            try
            {
                ReadBuildings();
            }
            catch (Exception ex)
            {
                Fail(ex);
                return m_UnitVersion;
            }
            foreach (Unit u in m_Units)
                into.Add(new UnitAnswer { Building = u.Building, Gate = u.Gate, Shed = u.Shed, On = u.On, Resting = u.Resting, Count = u.Count });
            foreach (Unit u in m_Ruins)
                into.Add(new UnitAnswer { Building = u.Building, Gate = u.Gate, Shed = u.Shed, Destroyed = true, Count = u.Count });
            return m_UnitVersion;
        }

        /// <summary>The standing sheds and pump houses with their ski area, appended to the caller's lists. No building is read again: the
        /// list is the last poll's.</summary>
        internal void AppendUnits(List<Entity> buildings, List<Entity> gates, List<OffSeasonRules.CloseKind> kinds)
        {
            if (!m_Game || m_Disabled)
                return;
            foreach (Unit u in m_Units)
            {
                buildings.Add(u.Building);
                gates.Add(u.Gate);
                kinds.Add(u.Shed ? OffSeasonRules.CloseKind.GroomingShed : OffSeasonRules.CloseKind.PumpHouse);
            }
        }

        /// <summary>Reads the buildings and trails now: a pump house or trail placed while the game is paused counts at once.</summary>
        internal void RereadUnits() => Ready();

        /// <summary>A pump house stands in this ski area by the last poll: also one that is switched off or rests off-season, never a destroyed one.</summary>
        internal bool HasPumpHouse(Entity gate)
        {
            if (gate == Entity.Null || !m_Game || m_Disabled)
                return false;
            for (int i = 0; i < m_Units.Count; i++)
                if (!m_Units[i].Shed && m_Units[i].Gate == gate)
                    return true;
            return false;
        }

        /// <summary>A grooming shed stands in this ski area, as HasPumpHouse.</summary>
        internal bool HasShed(Entity gate) => gate != Entity.Null && m_Game && !m_Disabled && m_Units.Exists(u => u.Shed && u.Gate == gate);

        /// <summary>The night that ends at this <paramref name="hour"/>: the trails whose turn it was and those groomed in full. True only in the hour from
        /// GroomCountHour on, and only while grooming needs a shed here and snowcats work.</summary>
        internal bool TryNightEnd(Entity gate, double hour, out int night, out int due, out int groomed)
        {
            night = due = groomed = 0;
            if (!(hour >= OperationsRules.GroomCountHour && hour < OperationsRules.GroomCountHour + 1.0) || !InForceFor(gate) || !m_Rated || !GroomsTonight(gate) ||
                !TryArea(gate, out AreaAnswer a))
                return false;
            night = Tonight();
            groomed = a.TonightTrails;
            due = a.TonightTrails + a.TonightMissed;
            return true;
        }

        /// <summary>What the pump houses of a ski area can feed. The player's question before he pays for snow guns.</summary>
        internal struct PumpFeed
        {
            public float GunsHa;         // the trails and cat tracks that have snow guns
            public float CanHa, AirC;    // what the pumps feed at once in this air: the air now, out of the gun season the reference
            public bool Off;             // every pump house is switched off or without power (not the ones the resort closed)
        }

        /// <summary>False without a pump house. The numbers are those of the pump house's own lines in the hub (SnowCapacityRules), from the last
        /// read of the city: the trail tool asks often.</summary>
        internal bool TryPumpFeed(Entity gate, out PumpFeed feed)
        {
            feed = new PumpFeed { AirC = SnowCapacityRules.ReferenceAirC };
            if (!HasPumpHouse(gate))
                return false;
            int pumps = 0;
            foreach (Unit u in m_Units)
                if (!u.Shed && u.Gate == gate && (u.On || u.Resting))
                    pumps += u.Count;
            feed.Off = pumps == 0;
            foreach (TrailFacts t in m_Facts.Values)
                if (t.Guns && t.Area.Gate == gate)
                    feed.GunsHa += t.AreaM2 / 10000f;
            if (InForceFor(gate) && m_Seasons.GunsMayRun(gate) && m_Areas.TryGetValue(gate, out Area a) && a.GunTrails.Count > 0 && math.isfinite(a.AirC))
                feed.AirC = a.AirC;
            feed.CanHa = SnowCapacityRules.CapacityM2(pumps, feed.AirC) / 10000f;
            return true;
        }

        /// <summary>The offer of snow guns for a ski area's trails.</summary>
        internal struct GunlessAnswer
        {
            public int Cost;             // for every trail of the list
            public float AreaM2;         // their area
            public int Closed;           // trails without guns that the player has closed: not in the list
            public bool SomeHave;        // a trail of the area has snow guns (cat tracks do not count)
        }

        /// <summary>The groomed trails and cat tracks without snow guns in a ski area with a pump house. The ones that the player has closed stay
        /// out. False with an empty list.</summary>
        internal bool TryGunless(Entity gate, List<Entity> into, out GunlessAnswer answer)
        {
            into.Clear();
            answer = default;
            if (!HasPumpHouse(gate) || !Ready())
                return false;
            foreach (KeyValuePair<Entity, TrailFacts> kv in m_Facts)
            {
                TrailFacts t = kv.Value;
                if (t.Area.Gate != gate)
                    continue;
                answer.SomeHave |= t.Guns && !t.CatTrack;
                if (t.Guns || !m_Trails.TrySnowGunsPrice(kv.Key, out int one))
                    continue;
                if (TrailRules.PlayerClosed(EntityManager.GetComponentData<SkiTrail>(kv.Key).m_Flags))
                {
                    answer.Closed++;
                    continue;
                }
                into.Add(kv.Key);
                answer.Cost += one;
                answer.AreaM2 += t.AreaM2;
            }
            return into.Count > 0;
        }

        /// <summary>There is work for an area's buildings of one kind, from the last snow pass: snow guns that want water, or a trail that
        /// asks for a groomer with snow enough for one. The caller adds the calendar (OffSeasonRules.WorkSeason). During the free season
        /// of an older city the guns need no pump house, so nothing is measured and the calendar alone decides.</summary>
        internal bool HasWork(Entity gate, OffSeasonRules.CloseKind kind)
        {
            if (!m_Game || m_Disabled || !m_InForce || !ForceOf(gate))
                return true;
            return m_Areas.TryGetValue(gate, out Area a) && (kind == OffSeasonRules.CloseKind.PumpHouse ? a.WantM2 > 0f : a.SnowToGroom);
        }

        /// <summary>What missed grooming costs a ski area in guests (GroomDemandRules), as the ski-day chance takes it. <paramref name="runs"/>:
        /// its trails. 1 while nothing is judged: the free season, before the trails have their ratings, and until a shed that the resort closed
        /// off-season is open again. <paramref name="costs"/>, when given, gets the open trails that cost guests, the dearest first. Reads
        /// the last poll's plan, never the buildings.</summary>
        internal double GroomDemandOf(Entity gate, List<Entity> runs, List<Entity> costs = null)
        {
            costs?.Clear();
            if (!InForceFor(gate) || !m_Rated || !m_Areas.TryGetValue(gate, out Area a) || a.Plan == null || (a.Sheds.Count == 0 && a.ShedsResting > 0))
                return 1.0;
            var mean = new GroomDemandRules.Mean();
            m_CostOf.Clear();
            foreach (Entity run in runs)
            {
                if (!m_Attractiveness.TryGetRunScore(run, out SkiResortAttractivenessSystem.RunScoreView view) || !view.Part.Counted)
                    continue;
                float factor = 1f;
                if (m_Facts.TryGetValue(run, out TrailFacts t) && t.Index >= 0 && t.Area == a && t.Index < a.Plan.Share.Length)
                {
                    GroomTrail g = a.Facts[t.Index];
                    factor = GroomDemandRules.TrailFactor(g.NeedsGroomer, g.IntervalDays, a.Plan.Share[t.Index]);
                }
                mean.Add(view.Part.Value, factor);
                if (costs != null && factor < 1f && view.Part.Value > 0.0)
                    m_CostOf.Add((run, view.Part.Value * (1f - factor)));
            }
            if (costs != null)
            {
                m_CostOf.Sort(s_Dearest);
                foreach ((Entity run, double _) in m_CostOf)
                    costs.Add(run);
            }
            return mean.Factor;
        }

        private readonly List<(Entity run, double cost)> m_CostOf = new List<(Entity, double)>();
        private static readonly Comparison<(Entity run, double cost)> s_Dearest = (x, y) =>
            x.cost != y.cost ? y.cost.CompareTo(x.cost) : x.run.Index.CompareTo(y.run.Index);

        /// <summary>Every trail has its rating: a plan is tonight's plan. False just after a load.</summary>
        internal bool Rated => m_Rated;

        /// <summary>What tonight's drives of a ski area are made from (Net, Plan, Tours, Sheds of the input). The tours' lists name its trails
        /// and sheds. False with nothing to drive: the grace, no shed, no plan, the season over.</summary>
        internal bool TryNightInput(Entity gate, SnowcatNightInput into, out NightTours tours)
        {
            tours = InForceFor(gate) && m_Rated && GroomsTonight(gate) ? ToursTonight(gate) : null;
            if (tours == null || tours.Tours.Count == 0 || !m_Areas.TryGetValue(gate, out Area a))
                return false;
            into.Net = a.Net;
            into.Plan = a.Plan;
            into.Tours = tours.Tours;
            into.Sheds = new List<SnowcatShed>();
            foreach (Unit u in a.Sheds)
            {
                float3 nose = math.mul(u.At.m_Rotation, new float3(0f, 0f, 1f));
                into.Sheds.Add(new SnowcatShed { Origin = u.At.m_Position.xz, YawRad = math.atan2(nose.x, nose.z), Door = u.Door, Groomers = u.Count });
            }
            return true;
        }

        /// <summary>A trail's grooming; false for a trail this system does not know (a bowl, a run area, no plan yet).</summary>
        internal bool TryGroom(Entity trail, out GroomAnswer answer)
        {
            answer = default;
            if (!Ready() || !m_Facts.TryGetValue(trail, out TrailFacts t) || t.Index < 0 || t.Area.Plan == null)
                return false;
            GroomTrail g = t.Area.Facts[t.Index];
            answer.Limited = InForceFor(t.Area.Gate) && g.NeedsGroomer;
            answer.IntervalDays = g.IntervalDays;
            answer.Share = t.Area.Plan.Share[t.Index];
            int own = t.Area.Net.OfInput[t.Index];
            answer.Tonight = g.NeedsGroomer && own >= 0 && t.Area.Net.DueOn(own, Tonight());
            return true;
        }

        /// <summary>Why a trail that is due is not groomed in full, and the part that is (percent). None: it is, or nothing limits it, or no
        /// plan holds it yet.</summary>
        internal RunGroomWhy GroomWhyOf(Entity trail, out int pct)
        {
            pct = 100;
            if (!m_Rated || !TryGroom(trail, out GroomAnswer g) || !g.Limited || g.IntervalDays <= 0)
                return RunGroomWhy.None;
            Area a = m_Facts[trail].Area;
            RunGroomWhy why = HubRules.GroomWhyOf(a.Sheds.Count, a.ShedsOff, g.Share, a.ShedsResting);
            pct = why == RunGroomWhy.None ? 100 : why == RunGroomWhy.Partly ? math.clamp((int)math.round(g.Share * 100f), 1, 99) : 0;
            return why;
        }

        /// <summary>What the pump houses do for a trail with snow guns, from its model's last pass. <paramref name="place"/>: 1 = the next one
        /// to get a pump, 0 = it does not wait.</summary>
        internal PumpSupply PumpSupplyOf(Entity trail, TrailSnowModel model, out int place)
        {
            place = 0;
            if (!m_Facts.TryGetValue(trail, out TrailFacts t) || !InForceFor(t.Area.Gate))
                return PumpSupply.Enough;
            Area a = t.Area;
            PumpSupply supply = HubRules.PumpSupplyOf(a.PumpHouses, a.PumpHousesOff, model.WantAreaM2 > 0f, model.GunShare, a.PumpHousesResting);
            int i = supply == PumpSupply.Short ? a.GunTrails.IndexOf(trail) : -1;
            if (i >= 0)
                place = a.Waits[i];
            return supply;
        }

        /// <summary>The trails with snow guns of a ski area in the player's order (also during the grace).</summary>
        internal void SnowOrder(Entity gate, List<Entity> into)
        {
            into.Clear();
            if (!Ready() || !m_Areas.TryGetValue(gate, out Area a))
                return;
            List<PumpTrail> guns = GunTrailsOf(a, out List<Entity> of);
            foreach (int i in SnowCapacityRules.OrderOf(guns))
                into.Add(of[i]);
        }

        /// <summary>An area's trails with snow guns, by its facts alone (no snow model).</summary>
        private List<PumpTrail> GunTrailsOf(Area a, out List<Entity> of)
        {
            var guns = new List<PumpTrail>();
            of = new List<Entity>();
            foreach (KeyValuePair<Entity, TrailFacts> kv in m_Facts)
            {
                TrailFacts t = kv.Value;
                if (!t.Guns || t.Area != a)
                    continue;
                of.Add(kv.Key);
                guns.Add(new PumpTrail
                {
                    Id = kv.Key.Index, AreaM2 = t.AreaM2, CatTrack = t.CatTrack, Lift = t.Lift, Band = t.Band, Grade = t.Grade, Start = t.Start, Rank = t.Rank,
                });
            }
            return guns;
        }

        /// <summary>A ski area's numbers (its Welcome Sign; Null = what belongs to none). Also during the grace: what the buildings would do.</summary>
        internal bool TryArea(Entity gate, out AreaAnswer answer)
        {
            answer = default;
            if (!Ready() || !m_Areas.TryGetValue(gate, out Area a) || a.Plan == null)
                return false;
            answer.Sheds = a.Sheds.Count;
            foreach (Unit u in a.Sheds)
                answer.Groomers += u.Count;
            answer.PumpHouses = a.PumpHouses;
            answer.Pumps = a.Pumps;
            answer.ShedsOff = a.ShedsOff;
            answer.PumpHousesOff = a.PumpHousesOff;
            int night = Tonight();
            foreach (int t in a.Net.Order)
            {
                if (!a.Net.DueOn(t, night))
                    continue;
                float share = a.Plan.Share[a.Net.InputOf[t]];
                answer.TonightHa += share * a.Net.Trails[t].AreaM2 / 10000f;
                if (HubRules.GroomedInFull(share))
                    answer.TonightTrails++;
                else
                    answer.TonightMissed++;
            }
            answer.GroomNeedHa = a.Plan.NeedHa;
            answer.GroomDoneHa = a.Plan.DoneHa;
            answer.PumpCapacityHa = a.CapacityM2 / 10000f;
            answer.PumpWantHa = a.WantM2 / 10000f;
            answer.PumpFedHa = a.FedM2 / 10000f;
            answer.PumpAirC = a.AirC;
            return true;
        }

        /// <summary>The coverage colors per trail while a shed or pump house is placed (<paramref name="selected"/> = Null, <paramref name="door"/>
        /// = the ghost's lot front) or selected. Ask every frame while they show: the door counts in steps of 8 m, so a resting ghost costs
        /// nothing, and a moving one gets LookBudgetMs a frame. The last colors stay until the new ones are ready, as vanilla's coverage does
        /// (CoveragePreviewSystem). A trail that is not in the answer has no color. The dictionary is this system's own: read it, do not
        /// keep it.</summary>
        internal IReadOnlyDictionary<Entity, CoverageLook> Coverage(bool shed, float2 door, Entity selected)
        {
            if (!math.all(math.isfinite(door)))
                return m_Look;
            if (--m_LookPoll <= 0 || !m_LookOf.known)
            {
                m_LookPoll = LookPollFrames;
                if (!Ready())
                {
                    CoverageOff();
                    return m_Look;
                }
            }
            if (m_LookSteps != null)
            {
                StepLook();              // the one that runs is finished first, else a fast ghost would never get colors
                return m_Look;
            }
            int own = -1;
            for (int i = 0; i < m_Units.Count && selected != Entity.Null; i++)
                if (m_Units[i].Building == selected && m_Units[i].Shed == shed)
                    own = i;
            var cell = (int2)math.floor(door / 8f);
            var key = (own >= 0 ? int2.zero : cell, own >= 0 ? selected : Entity.Null, shed, true);
            if (m_LookOf.Equals(key))
                return m_Look;
            if (own < 0)
                door = ((float2)cell + 0.5f) * 8f;
            Entity gate = own >= 0 ? m_Units[own].Gate : m_Ownership.TryNearestGateEntity(door, out Entity near, out _) ? near : Entity.Null;
            if (!m_Areas.TryGetValue(gate, out Area a) || a.Plan == null)
            {
                Show(key);
                return m_Look;
            }
            if (shed)
            {
                m_LookNext = key;
                m_LookArea = a;
                m_LookFound = new CoverageLook[a.Net.OfInput.Length];
                m_LookSteps = GroomCapacityRules.LookSteps(a.Net, a.Doors, a.Plan, door, own >= 0 ? a.Sheds.FindIndex(u => u.Building == selected) : -1, m_LookFound).GetEnumerator();
                StepLook();
                return m_Look;
            }
            Show(key);
            List<PumpTrail> guns = GunTrailsOf(a, out List<Entity> of);
            CoverageLook[] water = SnowCapacityRules.Look(guns, a.Pumps, own >= 0 && m_Units[own].On ? m_Units[own].Count : 0);   // a.Pumps holds the working ones
            for (int i = 0; i < water.Length; i++)
                m_Look[of[i]] = water[i];
            return m_Look;
        }

        /// <summary>An empty answer for a new question.</summary>
        private void Show((int2, Entity, bool, bool) key)
        {
            m_Look.Clear();
            m_LookOf = key;
            LookVersion++;
        }

        private void StepLook()
        {
            long t0 = Stopwatch.GetTimestamp();
            bool more = true;
            while (more && SkiFrameCost.Ms(t0) < LookBudgetMs)
                more = m_LookSteps.MoveNext();
            if (more)
                return;
            m_LookSteps = null;
            Show(m_LookNext);
            for (int i = 0; i < m_LookFound.Length; i++)
                if (m_LookFound[i] != CoverageLook.NotAsked)
                    m_Look[m_LookArea.Trails[i]] = m_LookFound[i];
        }

        /// <summary>The facts changed: the next question is answered anew (the old colors stay until then).</summary>
        private void ForgetLooks()
        {
            m_LookOf = default;
            m_LookSteps = null;
        }

        /// <summary>Nobody shows the colors any more.</summary>
        internal void CoverageOff()
        {
            ForgetLooks();
            if (m_Look.Count == 0)
                return;
            m_Look.Clear();
            LookVersion++;
        }

        /// <summary>Tonight's tours of a ski area (made once a night and per change), or null. During the grace the tours the sheds would
        /// drive.</summary>
        private NightTours ToursTonight(Entity gate)
        {
            if (!Ready() || !m_Areas.TryGetValue(gate, out Area a) || a.Plan == null)
                return null;
            int night = Tonight();
            if (a.Tours != null && a.Tours.Night == night)
                return a.Tours;
            a.Tours = new NightTours { Night = night, Tours = GroomCapacityRules.Tours(a.Net, a.Doors, a.Plan, night), Trails = new List<Entity>(a.Trails), Sheds = new List<Entity>() };
            foreach (Unit u in a.Sheds)
                a.Tours.Sheds.Add(u.Building);
            return a.Tours;
        }

        /// <summary>The answers are current (also while paused and during the grace); false outside a game or after a failure.</summary>
        private bool Ready()
        {
            if (!m_Game || m_Disabled)
                return false;
            try
            {
                Refresh();
                return true;
            }
            catch (Exception ex)
            {
                Fail(ex);
                return false;
            }
        }
    }
}
