// SkiRiderSystem, faults (rules: SkiFaultBook). Each loop over riders has a guard around one rider and each loop over lifts one around
// one lift: the rider or the lift comes out, the loop goes on. What no guard takes ends in the full release (ReleaseAllOnDisable), and
// custody starts again once, from a clean table, when nobody sits on a vehicle of ours any more (RetryStep).
// Costs nothing while nothing throws: a try block per rider is free on this runtime, and no guard runs inside a Burst job.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Creatures;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem : IFaultHill
    {
        private readonly SkiFaultBook m_Faults = new SkiFaultBook();
        private readonly List<Rider> m_FaultScratch = new List<Rider>();
        private string m_DevFault;      // the bridge seam: the site that throws next, null = none
        private int m_DevFaultTimes;

        internal SkiFaultBook Faults => m_Faults;

        /// <summary>Counts the custody's new starts after a full stop: the ski carriers start over with it.</summary>
        internal int Restarts { get; private set; }

        /// <summary>For the hub's problem row.</summary>
        internal SkiingOff OffState => m_InGame ? m_Faults.State : SkiingOff.On;

        internal bool IsLiftOut(Entity baseStation) => m_Faults.IsLiftOut(KeyOf(baseStation));

        private static long KeyOf(Entity e) => e == Entity.Null ? 0L : SkiFaultBook.Key(e.Index, e.Version);

        private static Entity EntityOf(long key) => new Entity { Index = SkiFaultBook.IndexOf(key), Version = SkiFaultBook.VersionOf(key) };

        private Entity CitizenOf(Entity creature) =>
            Live(creature) && EntityManager.TryGetComponent(creature, out Game.Creatures.Resident res) ? res.m_Citizen : Entity.Null;

        /// <summary>This guest failed once in this load: custody leaves it to the game.</summary>
        private bool IsFaultGuest(Entity creature) => m_Faults.PersonsOut > 0 && m_Faults.IsOut(KeyOf(creature), KeyOf(CitizenOf(creature)));

        /// <summary>A guard's answer to a fault at one person (SkiFaultBook.PutOut). False: throw on, the full release follows.</summary>
        internal bool PutOut(Entity body, string site, Exception e, FaultPart part = FaultPart.Riders) =>
            m_Faults.PutOut(part, KeyOf(body), KeyOf(CitizenOf(body)), site, e, m_Simulation.frameIndex, this);

        private bool PutLiftOut(Entity baseStation, string site, Exception e) =>
            m_Faults.PutLiftOut(KeyOf(baseStation), site, e, m_Simulation.frameIndex, this);

        void IFaultHill.Error(string line) => Mod.Log.Error(line);

        void IFaultHill.Free(long person)
        {
            FaultAt("release");
            FreePerson(EntityOf(person));
        }

        /// <summary>Releases this creature from any custody: from the table, from a ski carrier, or from a seat no table knows (a boarding or a
        /// handover that stopped halfway).</summary>
        private void FreePerson(Entity body)
        {
            EntityManager em = EntityManager;
            if (TryRider(body, out Rider r))
            {
                if (r.State == CustodyState.DeckSeat)
                {
                    LunchThrowAt("release");
                    NoteLunchEnded(r);
                    DeckStand(r, false);
                }
                m_OnCarrier.Remove(body);
                if (RiderLive(r))
                {
                    ReleaseRider(r, null);
                    return;
                }
            }
            m_OnCarrier.Remove(body);
            if (!Live(body) || !em.HasComponent<Game.Creatures.Resident>(body))
                return;
            if (em.TryGetComponent(body, out CurrentVehicle cv))
            {
                if (cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle) && em.HasComponent<SkiCustodyVehicle>(cv.m_Vehicle))
                    ReleaseFromCarrier(body, cv.m_Vehicle, Entity.Null);
                return;   // any other vehicle is the game's own
            }
            if (!em.HasComponent<HumanCurrentLane>(body))   // Board stopped between its two archetype changes: on no vehicle and on no lane
                ReleaseWrites(em, body, Compose(em, body), Entity.Null, false, true);
        }

        void IFaultHill.Drop(long person)
        {
            Entity body = EntityOf(person);
            m_OnCarrier.Remove(body);
            if (TryRider(body, out Rider r))
                Forget(r);
            LeaveParty(body);
        }

        void IFaultHill.LeaveToHeal(long person) => World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteStuck(EntityOf(person));

        /// <summary>The lift is built out of the ride loops (RefreshLoops skips it), so no guest is sent to it, boards it or waits for it; its
        /// riders and its line are released now, each with the book's double net.</summary>
        void IFaultHill.FreeLift(long lift)
        {
            Entity baseStation = EntityOf(lift);
            m_FaultScratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Host == baseStation && r.State != CustodyState.DeckSeat)
                    m_FaultScratch.Add(r);
            var failures = new HashSet<string>();   // each different failure once with its stack
            foreach (Rider r in m_FaultScratch)
            {
                Exception failed = SkiFaultBook.Out(KeyOf(r.Body), this);
                if (failed != null)
                    failures.Add(failed.ToString());
            }
            foreach (string failure in failures)
                Mod.Log.Error($"!!! Riders [fault] EXCEPTION in the release of a lift's riders, left to the heal:\n{failure}");
            m_ChairRev = int.MinValue;
            RefreshLoops();
        }

        /// <summary>The full stop: every rider out now, and the book says whether custody starts again.</summary>
        private void StopCustody(Exception e)
        {
            m_Disabled = true;
            string next = m_Faults.Stop(FaultPart.Riders, m_Simulation.frameIndex);
            Mod.Log.Error(ErrorLatch.Line(nameof(SkiRiderSystem), $": custody stops, every held rider is released now ({next})", e));
            ReleaseAllOnDisable();
        }

        /// <summary>Every frame while custody is off: when the book's time has come and nobody sits on a vehicle of ours, custody starts as it
        /// does after a load (the adoption finds the empty anchors again). The faulty guests and lifts stay out. Never throws.</summary>
        private void RetryStep()
        {
            uint now = m_Simulation.frameIndex;
            if (!m_Faults.RetryDue(FaultPart.Riders, now))
                return;
            try
            {
                bool clear = m_Riders.Count == 0 && m_BusRiders.Count == 0 && !AnyoneSeated(false);
                if (!m_Faults.Retry(FaultPart.Riders, now, clear))
                {
                    World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteCustodyOff(true, false);   // another pass for who is left
                    return;
                }
                World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteCustodyOn(true, false);
                bool lunchFailed = m_LunchFailed;
                ForgetAll();
                m_LunchFailed = lunchFailed;   // the lunch break stays off for the load
                m_AdoptPending = true;
                m_Disabled = false;
                Restarts++;
                Mod.Log.Info($"Riders [fault]: custody starts again at frame {now}; {m_Faults.PersonsOut} guest(s) and {m_Faults.LiftsOut} lift(s) stay out until " +
                             "the next load, and another full stop is final");
            }
            catch (Exception e)
            {
                StopCustody(e);   // the second stop: off until the next load
            }
        }

        /// <summary>A creature sits on a custody vehicle of ours (<paramref name="skiers"/>: on a ski carrier).</summary>
        internal bool AnyoneSeated(bool skiers)
        {
            EntityManager em = EntityManager;
            using (NativeArray<CurrentVehicle> all = m_Seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                foreach (CurrentVehicle cv in all)
                    if (em.Exists(cv.m_Vehicle) && em.TryGetComponent(cv.m_Vehicle, out SkiCustodyVehicle mark) &&
                        (!skiers || mark.m_Kind == SkiCustodyRules.KindSkiCarrier))
                        return true;
            return false;
        }

        // ================================================================ the bridge seam

        private static readonly string[] DevFaultSites = { "intake", "ride", "top", "trail", "lodge", "line", "lift", "release", "unknown" };

        /// <summary>Throws here while DevFault named this site.</summary>
        internal void FaultAt(string site)
        {
            if (m_DevFault == null || m_DevFault != site)
                return;
            if (--m_DevFaultTimes <= 0)
                m_DevFault = null;
            throw new InvalidOperationException($"bridge rider fault: a test exception at '{site}'");
        }

        /// <summary>Dev (bridge op rider fault): the next <paramref name="times"/> passes through this site throw. Returns the read.</summary>
        public string DevFault(string site, int times)
        {
            if (!string.IsNullOrEmpty(site) && Array.IndexOf(DevFaultSites, site) < 0)
                throw new ArgumentException($"fault: unknown site '{site}' ({string.Join(", ", DevFaultSites)})");
            m_DevFault = string.IsNullOrEmpty(site) ? null : site;
            m_DevFaultTimes = math.max(1, times);
            Mod.Log.Info($"Riders [dev]: fault armed at '{m_DevFault ?? "none"}', {m_DevFaultTimes} time(s)");
            return $"{{\"site\":\"{m_DevFault ?? ""}\",\"personsOut\":{m_Faults.PersonsOut},\"liftsOut\":{m_Faults.LiftsOut},\"state\":{(int)OffState}," +
                   $"\"disabled\":{(m_Disabled ? "true" : "false")},\"restarts\":{Restarts}}}";
        }
    }
}
