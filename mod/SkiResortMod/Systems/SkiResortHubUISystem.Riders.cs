// SkiResortHubUISystem, the lift riders (contract 63, 1.1 L3, docs/research/1.1/PLAN-1.1.md "L3 Lift UI"). Real citizens ride our lifts in
// custody (SkiRiderSystem, L1). The Lifts view shows, for the picked lift: Close lift (a check box), the riders on its chairs and in its
// line, the wait for the last skier in line, and up to LiftRiderRules.ListMax rider names. A name click selects that citizen (vanilla
// SetSelection: the game's own citizen panel opens). The view's "Follow a skier" button selects a random rider of the shown area and starts
// the vanilla follow camera (SelectedInfoUISystem.Focus, the panel's own follow button: ActionsSection.cs:312-314, 1.7.0f1). A world click on
// a rider is not offered: keeping 500 riders in the moving search tree costs 1.4 ms per tick (SPIKE-RESULTS Problem 4).
// Binding `liftRiders` (bindings.ts LiftRidersState): ready, sign, lifts [{entity, chair, line, held, waitS, wait, closed}] for the shown
// area's lifts with a base station, open, riders [{entity, name, state}] of the open lift, more. Panel binding, no Demand (it reads the
// stats rows the Lifts view's lifts$ already demands). Snapshot every LiftRiderRules.RefreshFrames frames while observed, and at once after
// a trigger or an area switch; pushed only when the snapshot changed.
// Triggers: ridersOpen (lift: Null = none), selectRider (creature), followSkier (lift), setLiftClosed (lift, closed).
// Reads SkiRiderSystem's public API only (L1-REPORT.md section 2): RidersOf, RequestClose. Main thread, UIUpdate.
// Engine notes: EngineNotes/SkiResortHubUISystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;            // EntityManager.TryGetComponent
using Colossal.UI.Binding;
using Game.Common;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private struct RiderCount
        {
            public Entity Base;
            public int Chair, Line, Held;
            public float WaitS;
            public LiftWaitGrade Grade;
            public bool Closed;
        }

        private struct RiderRowData
        {
            public Entity Body, Citizen;
            public CustodyState State;
        }

        private RawValueBinding m_LiftRidersBinding;
        private SkiRiderSystem m_RiderSystem;
        private bool m_RidersWasActive, m_RidersDirty, m_RidersReady;
        private int m_RidersFrame;
        private Entity m_RidersOpen, m_RidersSign;
        private int m_RidersMore;
        private readonly List<RiderCount> m_RiderCounts = new List<RiderCount>(8);
        private readonly List<RiderRowData> m_RiderRows = new List<RiderRowData>(LiftRiderRules.ListMax);
        private readonly List<int> m_RidersSig = new List<int>(64), m_RidersSigNow = new List<int>(64);
        private readonly List<Entity> m_RiderScratch = new List<Entity>(64);
        private readonly List<RiderRowData> m_RiderAll = new List<RiderRowData>(64);
        private readonly Random m_FollowRandom = new Random();

        // ---- The Close lift seam. L2 owns the rule (boarding stops, the chairs run empty, then hold) and the saved choice
        // (SkiLiftService bit 0 on the base station, SaveLayouts row 16); L3 owns the check box. Until L2 merges, the hub keeps the
        // player's choice for this load and queues each close into L1's SkiRiderSystem.RequestClose. At the L2 merge, IsLiftCloseRequested
        // reads SkiLiftService and SetLiftCloseRequested writes it (and keeps the RequestClose call). Nothing else here changes.
        private readonly HashSet<Entity> m_CloseAsked = new HashSet<Entity>();

        private bool IsLiftCloseRequested(Entity baseStation) => m_CloseAsked.Contains(baseStation);

        private string SetLiftCloseRequested(Entity baseStation, bool closed)
        {
            if (closed)
            {
                m_CloseAsked.Add(baseStation);
                RiderSystem?.RequestClose(baseStation);
                return RiderSystem != null ? "close queued" : "close noted (no custody core)";
            }
            m_CloseAsked.Remove(baseStation);
            return "open noted (L2 consumes it)";
        }

        private SkiRiderSystem RiderSystem => m_RiderSystem ?? (m_RiderSystem = World.GetExistingSystemManaged<SkiRiderSystem>());

        private void OnRidersOpen(Entity lift) =>
            Trigger("ridersOpen", new Request { Kind = RequestKind.RidersOpen, Entity = lift });

        private void OnSelectRider(Entity creature) =>
            Trigger("selectRider", new Request { Kind = RequestKind.SelectRider, Entity = creature });

        private void OnFollowSkier(Entity lift) =>
            Trigger("followSkier", new Request { Kind = RequestKind.FollowSkier, Entity = lift });

        private void OnSetLiftClosed(Entity lift, bool closed) =>
            Trigger("setLiftClosed", new Request { Kind = RequestKind.SetLiftClosed, Entity = lift, Bool = closed });

        /// <summary>A load: no open list, no remembered choice (L2's saved flag replaces the memory), a fresh push.</summary>
        private void ResetRiders()
        {
            m_RidersOpen = m_RidersSign = Entity.Null;
            m_RidersWasActive = false;
            m_RidersDirty = true;
            m_RidersSig.Clear();
            m_RiderCounts.Clear();
            m_RiderRows.Clear();
            m_RidersMore = 0;
            m_CloseAsked.Clear();
        }

        private void ApplyRiders(Request r)
        {
            switch (r.Kind)
            {
                case RequestKind.RidersOpen:
                    m_RidersOpen = r.Entity;
                    m_RidersDirty = true;
                    LastTriggerText = $"ridersOpen {Ent(r.Entity)}";
                    break;
                case RequestKind.SelectRider:
                    ApplySelectRider(r.Entity, r.Source);
                    break;
                case RequestKind.FollowSkier:
                    ApplyFollowSkier(r.Entity, r.Source);
                    break;
                case RequestKind.SetLiftClosed:
                {
                    Entity station = r.Entity;
                    if (!IsBaseStationRow(station))
                    {
                        LastTriggerText = $"setLiftClosed {Ent(station)}: refused, not a lift's base station";
                        Mod.Log.Info($"Hub [riders] Close lift refused for {Ent(station)}: not the base station of a lift{SourceSuffix(r.Source)}");
                        break;
                    }
                    string what = SetLiftCloseRequested(station, r.Bool);
                    m_RidersDirty = true;
                    LastTriggerText = $"setLiftClosed {Ent(station)} {r.Bool}: {what}";
                    Mod.Log.Info($"Hub [riders] Close lift {(r.Bool ? "on" : "off")} at base station {Ent(station)}: {what}{SourceSuffix(r.Source)}");
                    break;
                }
            }
        }

        /// <summary>A lift row whose entity is its base station (LiftStats.HasBase): the only lifts riders board.</summary>
        private bool IsBaseStationRow(Entity station)
        {
            if (station == Entity.Null || !EntityManager.Exists(station) || EntityManager.HasComponent<Deleted>(station))
                return false;
            int n = m_Stats.LiftCount;
            for (int i = 0; i < n; i++)
            {
                LiftStats l = m_Stats.GetLift(i);
                if (l.HasBase && l.Entity == station)
                    return true;
            }
            return false;
        }

        /// <summary>A name click: the vanilla selection (SelectedInfoUISystem.SetSelection, the citizen panel opens). The rider may have
        /// left custody since the last push; any live creature is still that citizen, so it is selected anyway.</summary>
        private void ApplySelectRider(Entity body, string source)
        {
            if (!EntityManager.Exists(body) || EntityManager.HasComponent<Deleted>(body))
            {
                LastTriggerText = $"selectRider {Ent(body)}: refused, gone";
                Mod.Log.Info($"Hub [riders] select refused: {Ent(body)} is gone{SourceSuffix(source)}");
                return;
            }
            m_SelectedInfo.SetSelection(body);
            LastTriggerText = $"selectRider {Ent(body)}: selected";
            Mod.Log.Info($"Hub [riders] selected rider {Ent(body)}{SourceSuffix(source)}");
        }

        /// <summary>"Follow a skier" of the picked lift: a random rider of that lift (on a chair when any, else in line), selected and
        /// followed by the vanilla orbit camera (SelectedInfoUISystem.Focus = the info panel's own follow button). The camera composes a seated
        /// rider from its carrier x Relative (SelectedInfoUISystem.GetRelativePosition, 1.7.0f1:735-759), so it tracks the rider on the moving
        /// chair. Any camera move by the player ends the follow (OrbitCameraController.EventCameraMove), as for every vanilla follow.
        /// `lift` is the lift row's entity (its base station); anything else is refused.</summary>
        private void ApplyFollowSkier(Entity lift, string source)
        {
            SkiRiderSystem riders = RiderSystem;
            if (riders == null)
            {
                LastTriggerText = "followSkier: refused, no custody core";
                Mod.Log.Info($"Hub [riders] follow refused: no SkiRiderSystem{SourceSuffix(source)}");
                return;
            }
            if (!IsBaseStationRow(lift))
            {
                LastTriggerText = $"followSkier {Ent(lift)}: refused, not a lift base station";
                Mod.Log.Info($"Hub [riders] follow refused for {Ent(lift)}: not the base station of a lift{SourceSuffix(source)}");
                return;
            }
            var chair = new List<Entity>(32);
            var line = new List<Entity>(32);
            riders.RidersOf(lift, CustodyState.Chair, chair);
            riders.RidersOf(lift, CustodyState.Line, line);
            riders.RidersOf(lift, CustodyState.Holding, line);
            Drop(chair);
            Drop(line);
            int k = LiftRiderRules.PickIndex(chair.Count, line.Count, m_FollowRandom.Next(), out bool fromChairs);
            if (k < 0)
            {
                LastTriggerText = $"followSkier {Ent(lift)}: no rider";
                Mod.Log.Info($"Hub [riders] follow: no rider on lift {Ent(lift)}{SourceSuffix(source)}");
                return;
            }
            Entity body = fromChairs ? chair[k] : line[k];
            m_SelectedInfo.SetSelection(body);
            m_SelectedInfo.Focus(body);
            LastTriggerText = $"followSkier {Ent(lift)}: {Ent(body)}";
            Mod.Log.Info($"Hub [riders] follow {Ent(body)} ({(fromChairs ? "on a chair" : "in line")}; {chair.Count} on chairs, {line.Count} in line " +
                         $"on lift {Ent(lift)}){SourceSuffix(source)}");
        }

        /// <summary>Drops a creature that is gone or Deleted (L1 drops a vanished rider at its next sweep; until then it may still list).</summary>
        private void Drop(List<Entity> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
                if (!EntityManager.Exists(list[i]) || EntityManager.HasComponent<Deleted>(list[i]))
                    list.RemoveAt(i);
        }

        /// <summary>`liftRiders`: a snapshot every RefreshFrames while observed (at once when dirty or newly observed), pushed when it changed.</summary>
        private void PushLiftRiders()
        {
            if (!m_LiftRidersBinding.active)
            {
                m_RidersWasActive = false;
                return;
            }
            bool first = !m_RidersWasActive;
            m_RidersWasActive = true;
            if (m_SelectedResort != m_RidersSign)
                m_RidersDirty = true;
            if (!first && !m_RidersDirty && ++m_RidersFrame < LiftRiderRules.RefreshFrames)
                return;
            m_RidersFrame = 0;
            m_RidersDirty = false;
            SnapshotRiders();
            if (!first && SameSig())
                return;
            m_RidersSig.Clear();
            m_RidersSig.AddRange(m_RidersSigNow);
            m_LiftRidersBinding.Update();
        }

        private bool SameSig()
        {
            if (m_RidersSig.Count != m_RidersSigNow.Count)
                return false;
            for (int i = 0; i < m_RidersSig.Count; i++)
                if (m_RidersSig[i] != m_RidersSigNow[i])
                    return false;
            return true;
        }

        /// <summary>Counts per lift of the shown area, and the open lift's first ListMax riders. RidersOf walks the rider table once per
        /// call: 3 calls per lift of one area every RefreshFrames frames.</summary>
        private void SnapshotRiders()
        {
            m_RiderCounts.Clear();
            m_RiderRows.Clear();
            m_RidersMore = 0;
            m_RidersSign = m_SelectedResort;
            SkiRiderSystem riders = RiderSystem;
            m_RidersReady = riders != null;
            m_RidersSigNow.Clear();
            m_RidersSigNow.Add(m_RidersReady ? 1 : 0);
            m_RidersSigNow.Add(m_RidersSign.Index);
            m_RidersSigNow.Add(m_RidersSign.Version);
            m_RidersSigNow.Add(m_RidersOpen.Index);
            m_RidersSigNow.Add(m_RidersOpen.Version);
            if (riders == null)
                return;
            bool openSeen = false;
            int n = m_Stats.LiftCount;
            for (int i = 0; i < n; i++)
            {
                LiftStats l = m_Stats.GetLift(i);
                if (!l.HasBase || l.Sign != m_RidersSign)
                    continue;
                var c = new RiderCount
                {
                    Base = l.Entity,
                    Chair = riders.RidersOf(l.Entity, CustodyState.Chair),
                    Held = riders.RidersOf(l.Entity, CustodyState.Holding),
                    Closed = IsLiftCloseRequested(l.Entity),
                };
                c.Line = riders.RidersOf(l.Entity, CustodyState.Line) + c.Held;
                c.WaitS = LiftRiderRules.WaitSeconds(c.Line, l.CapacityPerHour);
                c.Grade = LiftRiderRules.Grade(c.Line, l.CapacityPerHour, l.RideTimeS);
                m_RiderCounts.Add(c);
                m_RidersSigNow.Add(c.Base.Index);
                m_RidersSigNow.Add(c.Chair);
                m_RidersSigNow.Add(c.Line);
                m_RidersSigNow.Add(c.Held);
                m_RidersSigNow.Add((int)c.Grade);
                m_RidersSigNow.Add(c.WaitS < 0f ? -1 : (int)Math.Round(c.WaitS / 6f));   // a tenth of a minute moves the shown number
                m_RidersSigNow.Add(c.Closed ? 1 : 0);
                if (l.Entity == m_RidersOpen)
                    openSeen = true;
            }
            if (!openSeen)
                return;
            m_RiderAll.Clear();
            CollectRiders(riders, CustodyState.Chair);
            CollectRiders(riders, CustodyState.Holding);
            CollectRiders(riders, CustodyState.Line);
            m_RiderAll.Sort((a, b) =>
            {
                int ra = LiftRiderRules.ListRank(a.State), rb = LiftRiderRules.ListRank(b.State);
                return ra != rb ? ra.CompareTo(rb) : a.Body.Index.CompareTo(b.Body.Index);
            });
            for (int i = 0; i < m_RiderAll.Count && i < LiftRiderRules.ListMax; i++)
            {
                m_RiderRows.Add(m_RiderAll[i]);
                m_RidersSigNow.Add(m_RiderAll[i].Body.Index);
                m_RidersSigNow.Add((int)m_RiderAll[i].State);
            }
            m_RidersMore = LiftRiderRules.More(m_RiderAll.Count);
            m_RidersSigNow.Add(m_RidersMore);
        }

        private void CollectRiders(SkiRiderSystem riders, CustodyState state)
        {
            m_RiderScratch.Clear();
            riders.RidersOf(m_RidersOpen, state, m_RiderScratch);
            foreach (Entity body in m_RiderScratch)
            {
                if (!EntityManager.Exists(body) || EntityManager.HasComponent<Deleted>(body))
                    continue;
                Entity citizen = EntityManager.TryGetComponent(body, out Game.Creatures.Resident res) ? res.m_Citizen : Entity.Null;
                m_RiderAll.Add(new RiderRowData { Body = body, Citizen = citizen, State = state });
            }
        }

        private void WriteLiftRiders(IJsonWriter writer)
        {
            try
            {
                WriteLiftRidersState(writer);
            }
            catch (Exception e)
            {
                WriterFailed(writer, "liftRiders", e);
            }
        }

        /// <summary>bindings.ts LiftRidersState (one shape: every field, every time).</summary>
        private void WriteLiftRidersState(IJsonWriter writer)
        {
            writer.TypeBegin("SkiResortMod.LiftRidersState");
            writer.PropertyName("ready");
            writer.Write(m_RidersReady);
            writer.PropertyName("sign");
            UnityWriters.Write(writer, m_RidersSign);
            writer.PropertyName("lifts");
            writer.ArrayBegin(m_RiderCounts.Count);
            foreach (RiderCount c in m_RiderCounts)
            {
                writer.TypeBegin("SkiResortMod.LiftRiderCount");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, c.Base);
                writer.PropertyName("chair");
                writer.Write(c.Chair);
                writer.PropertyName("line");
                writer.Write(c.Line);
                writer.PropertyName("held");
                writer.Write(c.Held);
                writer.PropertyName("waitS");
                writer.Write(Fin(c.WaitS));
                writer.PropertyName("wait");
                writer.Write((int)c.Grade);
                writer.PropertyName("closed");
                writer.Write(c.Closed);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("open");
            UnityWriters.Write(writer, m_RidersOpen);
            writer.PropertyName("riders");
            writer.ArrayBegin(m_RiderRows.Count);
            foreach (RiderRowData r in m_RiderRows)
            {
                writer.TypeBegin("SkiResortMod.RiderRow");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, r.Body);
                writer.PropertyName("name");
                // The vanilla Name shape (names.CustomName / FormattedName / LocalizedName, NameSystem.cs:74-110): the UI renders it with
                // LocalizedEntityName, as vanilla's own citizen lists do. A rider without a citizen (never seen) writes its creature's name.
                m_NameSystem.BindName(writer, r.Citizen != Entity.Null && EntityManager.Exists(r.Citizen) ? r.Citizen : r.Body);
                writer.PropertyName("state");
                writer.Write((int)r.State);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("more");
            writer.Write(m_RidersMore);
            writer.TypeEnd();
        }
    }
}
