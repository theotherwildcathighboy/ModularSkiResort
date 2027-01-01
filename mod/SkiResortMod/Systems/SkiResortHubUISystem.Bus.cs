// SkiResortHubUISystem, the Ski Bus Stops.
// Binding `busStops` (bindings.ts BusStopRow): per stop its buses, the next one up, the last one home, the people and the money. The stops are
// rows of `buildings` (.Buildings.cs), and the Buildings view joins the two by entity. Rules and writer: SkiBusCardRules (BindingBatch tests
// it); the numbers come from the bus system (SkiBusDesk). A stop it knows nothing about has no row.
// Rebuilt every BusRefreshFrames while observed, at once after a click, and pushed only when it changed.
// Triggers: busUnits (buy or sell a bus), busRoute (whose buses serve a stop).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Buildings;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int BusRefreshFrames = 30;

        private readonly ArrayPush m_BusPush = new ArrayPush("busStops");
        private RawValueBinding m_BusBinding;
        private List<SkiBusCardRules.Row> m_BusRows = new List<SkiBusCardRules.Row>(4), m_BusScratch = new List<SkiBusCardRules.Row>(4);
        private int m_BusTicks, m_BusRevision;

        private void OnBusUnits(Entity stop, bool buy) => Trigger("busUnits", new Request { Kind = RequestKind.BusUnits, Entity = stop, Bool = buy });

        private void ApplyBusUnits(Request r)
        {
            bool done = SkiBusDesk.Current != null && SkiBusDesk.Current.ChangeBuses(r.Entity, r.Bool, "hub" + SourceSuffix(r.Source));
            LastTriggerText = $"busUnits {SkiLog.Ent(r.Entity)} {(r.Bool ? "buy" : "sell")}: {(done ? "done" : "refused")}";
            m_BusTicks = m_CardTicks = 0;   // the row and the card at once
        }

        private void OnBusRoute(Entity stop, Entity home) => Trigger("busRoute", new Request { Kind = RequestKind.BusRoute, Entity = stop, Entity2 = home });

        private void ApplyBusRoute(Request r)
        {
            bool done = SkiBusDesk.Current != null && SkiBusDesk.Current.ChooseRoute(r.Entity, r.Entity2, "hub" + SourceSuffix(r.Source));
            LastTriggerText = $"busRoute {SkiLog.Ent(r.Entity)} to {SkiLog.Ent(r.Entity2)}: {(done ? "done" : "refused")}";
            m_BusTicks = m_CardTicks = 0;
        }

        /// <summary>A load: no rows known, a fresh push.</summary>
        private void ResetBus()
        {
            m_BusPush.Reset();
            m_BusRows.Clear();
            m_BusTicks = 0;
            m_BusRevision++;
        }

        private void PushBus()
        {
            bool active = m_BusBinding.active;
            if (active && (!m_BusPush.WasActive || --m_BusTicks <= 0))
            {
                m_BusTicks = BusRefreshFrames;
                RefreshBus();
            }
            PushArray(m_BusPush, active, m_BusRevision, m_BusRows.Count);
        }

        private void RefreshBus()
        {
            List<SkiBusCardRules.Row> rows = m_BusScratch;
            rows.Clear();
            foreach (BuildingRowRules.Row b in m_BuildingRows)
                if (b.Kind == BuildingKind.Depot && TryBusRow(LiftCensusSystem.Ent(b.Building), LiftCensusSystem.Ent(b.Sign), b.State, out SkiBusCardRules.Row row))
                    rows.Add(row);
            bool same = rows.Count == m_BusRows.Count;
            for (int i = 0; same && i < rows.Count; i++)
                same = rows[i].Equals(m_BusRows[i]);
            if (same)
                return;
            m_BusScratch = m_BusRows;
            m_BusRows = rows;
            m_BusRevision++;
        }

        /// <summary>A stop that is open, or that the resort closed for the summer: its reason names the month it opens in. The player switched any
        /// other one off, or it is a ruin, and then its state says all.</summary>
        private bool TryBusRow(Entity stop, Entity sign, BuildingState state, out SkiBusCardRules.Row row)
        {
            row = default;
            if (!EntityManager.Exists(stop) || !SkiBusDesk.TryCard(stop, out SkiBusCard card) ||
                (state != BuildingState.Open && !(state == BuildingState.Closed && card.Why == BusWhyNot.AreaClosed)))
                return false;
            if (card.StopMonthly < 0)
                card.StopMonthly = StopUpkeep(stop);
            card.HomeName = card.Home.IsNull ? "" : StopName(LiftCensusSystem.Ent(card.Home));
            for (int i = 0; card.Choices != null && i < card.Choices.Count; i++)
            {
                BusChoice c = card.Choices[i];
                c.Name = StopName(LiftCensusSystem.Ent(c.Home));
                card.Choices[i] = c;
            }
            return SkiBusCardRules.TryRow(LiftCensusSystem.Ref(stop), card, m_Time.normalizedTime * 24.0, MergeSystem.CityMoney(),
                                          SeasonWindowRules.OpenMonth(m_Seasons.SavedOf(sign)), out row);
        }

        private string StopName(Entity stop) =>
            m_NameSystem.TryGetCustomName(stop, out string custom) && !string.IsNullOrEmpty(custom) ? LodgeNumberRule.DisplayName(custom) : StreetOf(stop);

        /// <summary>The address as the game writes the one of a house. "" without a street.</summary>
        private string StreetOf(Entity stop)
        {
            if (!BuildingUtils.GetAddress(EntityManager, stop, out Entity road, out int number) || road == Entity.Null)
                return "";
            string street = m_NameSystem.GetRenderedLabelName(road);
            string format = null;
            Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary?.TryGetValue("Assets.ADDRESS_NAME_FORMAT", out format);
            return string.IsNullOrEmpty(street) ? "" : (string.IsNullOrEmpty(format) ? "{NUMBER} {ROAD}" : format).Replace("{ROAD}", street).Replace("{NUMBER}", number.ToString());
        }

        /// <summary>The building's own upkeep a month, as its card names it (OwnCard).</summary>
        private int StopUpkeep(Entity stop) =>
            TryOwn(PrefabNameOf(stop), out OwnBuilding own) && EntityManager.TryGetComponent(stop, out Building data)
                ? (int)Math.Round(AtServiceBudget(stop, own.Upkeep) * (BuildingUtils.CheckOption(data, BuildingOption.Inactive) ? OperationsPrices.OffShare : 1f)) : -1;

        private void WriteBusStops(IJsonWriter writer) => SkiBusCardRules.Write(writer, m_BusRows, s_WriteEntityRef);
    }
}
