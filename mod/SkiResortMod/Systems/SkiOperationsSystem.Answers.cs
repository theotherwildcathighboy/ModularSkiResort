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
            public int Sheds, Groomers, PumpHouses, Pumps;
            public float GroomNeedHa, GroomDoneHa;                 // per night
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

        /// <summary>Grooming needs a shed and snowmaking a pump house now.</summary>
        internal bool InForce
        {
            get
            {
                if (m_Game && !m_Disabled && !m_SeasonRead)
                    ReadSeason(store: false);   // asked before the first simulation frame of a load (a paused city)
                return m_InForce && !m_Disabled;
            }
        }

        /// <summary>An older city in its free season: the hub's notice.</summary>
        internal bool InGrace => m_Game && !m_Disabled && !InForce;

        /// <summary>The trail gets a machine of its own (SkiGroomerSystem): always without the limits and on a cat track, else when a groomer
        /// gets to it but has no way there over the snow. The others are driven by the snowcats of the sheds (TryNightInput). A trail that
        /// no plan holds yet waits: Revision moves with its plan.</summary>
        internal bool GetsMachine(Entity trail, bool catTrack) =>
            catTrack || !InForce ||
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

        /// <summary>Every trail has its rating: a plan is tonight's plan. False just after a load.</summary>
        internal bool Rated => m_Rated;

        /// <summary>What tonight's drives of a ski area are made from (Net, Plan, Tours, Sheds of the input). The tours' lists name its trails
        /// and sheds. False with nothing to drive: the grace, no shed, no plan.</summary>
        internal bool TryNightInput(Entity gate, SnowcatNightInput into, out NightTours tours)
        {
            tours = InForce && m_Rated ? ToursTonight(gate) : null;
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
            answer.Limited = InForce && g.NeedsGroomer;
            answer.IntervalDays = g.IntervalDays;
            answer.Share = t.Area.Plan.Share[t.Index];
            int own = t.Area.Net.OfInput[t.Index];
            answer.Tonight = g.NeedsGroomer && own >= 0 && t.Area.Net.DueOn(own, Tonight());
            return true;
        }

        /// <summary>A gun trail's water at the last pass: the part of its guns that has it, and its place in the queue (0 = first). False
        /// during the grace and for a trail without guns.</summary>
        internal bool TryPump(Entity trail, out float share, out int place)
        {
            share = 1f;
            place = -1;
            if (!InForce || !m_Facts.TryGetValue(trail, out TrailFacts t))
                return false;
            int i = t.Area.GunTrails.IndexOf(trail);
            if (i < 0)
                return false;
            var shares = new float[t.Area.Queue.Count];
            SnowCapacityRules.Assign(t.Area.Queue, t.Area.CapacityM2, shares);
            share = shares[i];
            place = Array.IndexOf(SnowCapacityRules.QueueOf(t.Area.Queue), i);
            return true;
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
            var guns = new List<PumpTrail>();
            var of = new List<Entity>();
            foreach (TrailSystem.Entry t in m_Trails.Trails())
            {
                RunFeatures f = TrailRules.FeaturesOf(t.Trail.m_Kind, t.Trail.m_Flags);
                if (!f.Snowmaking || !m_Facts.TryGetValue(t.Entity, out TrailFacts facts) || facts.Area != a)
                    continue;
                of.Add(t.Entity);
                guns.Add(new PumpTrail
                {
                    Id = t.Entity.Index, AreaM2 = TrailRules.AreaM2(t.Shape), CatTrack = f.IsCatTrack, Lift = facts.Lift, Band = facts.Band, Grade = facts.Grade, Start = facts.Start,
                });
            }
            CoverageLook[] water = SnowCapacityRules.Look(guns, a.Pumps, own >= 0 ? m_Units[own].Count : 0);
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
