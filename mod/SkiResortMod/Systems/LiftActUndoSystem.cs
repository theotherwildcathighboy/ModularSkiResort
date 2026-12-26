// Takes back the stations of a lift act that did not get its line (ResortLiftBuildSystem.Queue, all or nothing).
// A station gets the Deleted tag, and the city gets back what the game charged for it: Recent.m_ModificationCost, which the game writes on the
// building when it charges (ApplyObjectsSystem.cs:705). The game's own bulldozer pays only a share of it (EconomyPrefab.m_BuildRefundPercentage).
// Scheduling (load-bearing): UpdateBefore<LiftActUndoSystem, SubElementDeleteSystem>(PostTool), as SkiDeleteAllSystem: vanilla then takes the
// station's sub-nets, power graph and props in the same frame. PostTool runs paused too.

using System.Collections.Generic;
using Colossal.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftActUndoSystem : GameSystemBase
    {
        private readonly List<(Entity station, long paid)> m_Take = new List<(Entity station, long paid)>();
        private readonly List<int> m_Late = new List<int>();   // requests of the station placer that are not decided yet
        private StationPlaceToolSystem m_Placer;
        private CitySystem m_City;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Placer = World.GetOrCreateSystemManaged<StationPlaceToolSystem>();
            Mod.Log.Info($"{nameof(LiftActUndoSystem)} created");
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Take.Clear();
            m_Late.Clear();
        }

        /// <summary>A station the placer still has in hand goes as soon as it stands.</summary>
        internal void TakeWhenPlaced(int serial) => m_Late.Add(serial);

        private void TakeLate()
        {
            for (int i = m_Late.Count - 1; i >= 0; i--)
            {
                bool known = m_Placer.TryGetOutcome(m_Late[i], out StationPlaceToolSystem.PlaceOutcome o) && o != null;
                if (known && o.Status == StationPlaceToolSystem.PlaceStatus.Pending)
                    continue;
                m_Late.RemoveAt(i);
                if (known && o.Placed != Entity.Null)
                    Take(o.Placed, o.Paid);
            }
        }

        /// <summary><paramref name="paid"/>: what the placer saw leave the city's money, used when the building does not know its price.</summary>
        internal void Take(Entity station, long paid) => m_Take.Add((station, paid));

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)
        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftActUndoSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Take.Count == 0 && m_Late.Count == 0)
                return;
            try
            {
                TakeLate();
                foreach ((Entity station, long seen) in m_Take)
                {
                    if (!EntityManager.Exists(station) || EntityManager.HasComponent<Deleted>(station))
                        continue;   // the player was faster: his bulldozer paid
                    long paid = EntityManager.TryGetComponent(station, out Recent recent) && recent.m_ModificationCost > 0 ? recent.m_ModificationCost : System.Math.Max(0L, seen);
                    EntityManager.AddComponent<Deleted>(station);
                    Entity city = m_City.City;
                    bool booked = city != Entity.Null && EntityManager.TryGetComponent(city, out PlayerMoney _);
                    if (booked)
                    {
                        PlayerMoney money = EntityManager.GetComponentData<PlayerMoney>(city);
                        money.Add((int)System.Math.Min(int.MaxValue, paid));
                        EntityManager.SetComponentData(city, money);
                    }
                    Mod.Log.Info($"LiftAct [undo]: station {SkiLog.Ent(station)} taken back, {(booked ? $"{paid} refunded" : "no PlayerMoney: nothing refunded")}");
                }
            }
            catch (System.Exception e)
            {
                m_Error.Fail(nameof(LiftActUndoSystem), " — a station of a failed lift can stay", e);
            }
            finally
            {
                m_Take.Clear();
            }
        }
    }
}
