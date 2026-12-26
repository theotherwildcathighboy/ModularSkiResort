// SkiCarrierSystem, faults (rules: SkiFaultBook, the release: SkiRiderSystem.Faults.cs). A guard around each skier of the event loop, the
// top handoff and the load's adoption puts that skier out alone. What no guard takes stops all skiers (DrainWhileDisabled releases them),
// and they start again once, when the book's time has come and nobody sits on a ski carrier.

using System;
using Game.Creatures;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private int m_RiderRestarts;   // SkiRiderSystem.Restarts this system started with

        private bool HasState(Entity body)
        {
            for (int i = 0; i < m_States.Length; i++)
                if (m_States[i].Body == body)
                    return true;
            return false;
        }

        /// <summary>A guard's answer to a fault at the skier of state <paramref name="i"/> (−1: in no state yet): the state goes, the skier is
        /// released, its carrier retires once it is empty. Throws on when the book asks for the full stop.</summary>
        private void PutSkierOut(int i, Entity body, string site, Exception e)
        {
            if (i >= 0 && i < m_States.Length && m_States[i].Body == body)
                Remove(i, m_States[i]);
            if (!m_Riders.PutOut(body, site, e, FaultPart.Skiers))
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();   // with the stack of the fault itself
        }

        private Entity SkiCarrierUnder(Entity body)
        {
            EntityManager em = EntityManager;
            return Live(body) && em.HasComponent<CurrentVehicle>(body) && em.GetComponentData<CurrentVehicle>(body).m_Vehicle is Entity v && Live(v) &&
                   em.HasComponent<SkiCustodyVehicle>(v) && em.GetComponentData<SkiCustodyVehicle>(v).m_Kind == SkiCustodyRules.KindSkiCarrier
                ? v : Entity.Null;
        }

        /// <summary>The custody started again from a clean table (SkiRiderSystem.Restarts), nobody sat on a carrier: so do the carriers.</summary>
        private void StartWithRiders()
        {
            m_Job.Complete();
            for (int i = m_States.Length - 1; i >= 0; i--)
                Remove(i, m_States[i]);
            RetireCarriers();
            ForgetAll();
            StartOver();
        }

        private void StopSkiers(string where, Exception e)
        {
            m_Disabled = true;
            m_DrainOwed = true;           // next frame: every skier on a carrier is released (DrainWhileDisabled)
            m_Riders.TopHandoff = null;   // the rider system releases at the top again
            ArmBootWalk(false);           // the hidden walk again
            DropTraffic();                // the traffic estimate again
            string next = m_Riders.Faults.Stop(FaultPart.Skiers, m_Simulation.frameIndex);
            Mod.Log.Error(ErrorLatch.Line(nameof(SkiCarrierSystem), $"{where}: skiers stop, every skier on a ski carrier is released next frame ({next})", e));
        }

        /// <summary>The state after ForgetAll that a load and a new start share.</summary>
        private void StartOver()
        {
            m_Disabled = m_DrainOwed = false;
            m_AdoptPending = m_Armed;
            m_RiderRestarts = m_Riders.Restarts;
            m_Riders.TopHandoff = m_Armed ? m_Handoff : null;
            m_HomePractice = m_HomePractice ?? NotePractice;
            m_Riders.HomePractice = m_Armed ? m_HomePractice : null;   // a family's way home keeps each member's practice day
            ArmBootWalk(m_Armed);   // the boot walk hooks (SkiCarrierSystem.BootWalk.cs)
        }

        /// <summary>Every frame while skiers are off. Never throws.</summary>
        private void RetryStep()
        {
            uint now = m_Simulation.frameIndex;
            SkiFaultBook book = m_Riders.Faults;
            if (!book.RetryDue(FaultPart.Skiers, now))
                return;
            try
            {
                SkiCustodyHeal heal = World.GetExistingSystemManaged<SkiCustodyHeal>();
                bool clear = !m_DrainOwed && m_States.Length == 0 && m_Retire.Count == 0 && !m_Riders.AnyoneSeated(true) && !book.Stopped(FaultPart.Riders);
                if (!book.Retry(FaultPart.Skiers, now, clear))
                {
                    heal?.NoteCustodyOff(false, true);   // another pass for who is left
                    return;
                }
                heal?.NoteCustodyOn(false, true);
                m_Job.Complete();
                ForgetAll();
                StartOver();
                Mod.Log.Info($"Skiers [fault]: skiers start again at frame {now}; another full stop is final");
            }
            catch (Exception e)
            {
                StopSkiers(" at the new start", e);
            }
        }
    }
}
