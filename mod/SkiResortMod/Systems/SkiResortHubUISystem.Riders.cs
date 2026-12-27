// SkiResortHubUISystem, the lift riders. Real citizens ride our lifts in
// custody (SkiRiderSystem, L1). The Lifts view shows, for the picked lift: Close lift (a check box), the riders on its chairs and in its
// line, the skiers on a run after it (on ski carriers, visible), the skiers on the way (hidden), and up to LiftRiderRules.ListMax rider names. A name click selects that
// citizen (vanilla SetSelection: the game's own citizen panel opens). The block's "Follow a skier" button selects a random rider of that lift
// and starts the vanilla follow camera (SelectedInfoUISystem.Focus, the panel's own follow button: ActionsSection.cs:312-314, 1.7.0f1). A click on
// a rider in the world is SkiWorldPickSystem.
// Binding `liftRiders` (bindings.ts LiftRidersState): ready, sign, lifts [{entity, chair, line, held, way, skiing, wait, closed,
// service, shared, topEnd}] for the shown area's lifts with a base station (one entry per base station), open, riders [{entity, name, state}] of the open lift, more. Panel binding, no Demand (it reads the
// stats rows the Lifts view's lifts$ already demands). Snapshot every LiftRiderRules.RefreshFrames frames while observed, and at once after
// a trigger, an area switch or a Close lift / Open lift applied (SkiRiderSystem.ServiceRevision); pushed only when the snapshot changed.
// Triggers: ridersOpen (lift: Null = none), selectRider (creature), selectSkier (citizen), followSkier (lift), setLiftClosed (lift, closed), setLiftSummer (lift, open).
// Reads SkiRiderSystem's public API only (L1-REPORT.md section 2, L2-REPORT.md section 2): DayCounts, RidersOf(Holding), ServiceOf,
// IsPlayerClosed, ServiceRevision, RequestClose / RequestOpen, and L3's HubRiders (SkiRiderSystem.Hub.cs: the visible riders to name).
// Main thread, UIUpdate.
// Engine notes: EngineNotes/SkiResortHubUISystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;            // EntityManager.TryGetComponent
using Colossal.UI.Binding;
using Game.Citizens;
using Game.Common;
using Game.UI.InGame;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private struct RiderCount
        {
            public Entity Base;
            public int Chair, Line, Held, Way, Skiing, Shared;
            public LiftWaitGrade Grade;
            public bool Closed;
            public LiftServiceState Service;
            public LiftClosedWhy ClosedWhy;   // why a closed / closing lift takes no riders
            public int OpensMin;   // the clock minute avalanche control lets it open (ClosedWhy Opening), -1 none or unknown
            public byte TopEnd;   // LiftTopEnd of the lift at this base (SkiCarrierSystem.TopEndOf)
            public byte Feed;   // LiftFeed of the lift at this base (SkiCarrierSystem.FeedOf)
        }

        private struct RiderRowData
        {
            public Entity Body, Citizen;
            public CustodyState State;
            public int Level, Flags;   // SkiCarrierSystem.LevelOf (-1 unknown), RiderRow flags
        }

        private RawValueBinding m_LiftRidersBinding;
        private SkiRiderSystem m_RiderSystem;
        private bool m_RidersWasActive, m_RidersDirty, m_RidersReady;
        private int m_RidersFrame;
        private Entity m_RidersOpen, m_RidersSign;
        private int m_RidersMore, m_RidersServiceRev;
        private readonly List<RiderCount> m_RiderCounts = new List<RiderCount>(8);
        private readonly List<RiderRowData> m_RiderRows = new List<RiderRowData>(LiftRiderRules.ListMax);
        private readonly List<int> m_RidersSig = new List<int>(64), m_RidersSigNow = new List<int>(64);
        private readonly List<Entity> m_RiderChair = new List<Entity>(64), m_RiderHeld = new List<Entity>(16), m_RiderLine = new List<Entity>(64);
        private readonly List<RiderRowData> m_RiderAll = new List<RiderRowData>(64);
        private readonly Random m_FollowRandom = new Random();

        // ---- Close lift (L2 owns the rule and the saved choice: SkiLiftService bit 0 on the base station, SaveLayouts row 16; L3 owns the
        // check box). SkiRiderSystem queues the request and applies it at its next update; the box reads the saved choice back
        // (IsPlayerClosed), and the Closing / Closed word reads ServiceOf. One base station may load two lifts (LQ6): the flag is the
        // station's, so it closes both (the tooltip says so).
        private string SetLiftCloseRequested(Entity baseStation, bool closed)
        {
            SkiRiderSystem riders = RiderSystem;
            if (riders == null)
                return "refused (no custody core)";
            if (closed)
                riders.RequestClose(baseStation);
            else
                riders.RequestOpen(baseStation);
            return closed ? "close queued" : "open queued";
        }

        private SkiRiderSystem RiderSystem => m_RiderSystem ?? (m_RiderSystem = World.GetExistingSystemManaged<SkiRiderSystem>());

        private SkiCarrierSystem m_CarrierSystem;
        private SkiLiftChargeSystem m_ChargeSystem;   // a season-closed lift reads no feed

        /// <summary>LiftRiderCount.topEnd (1.1): SkiCarrierSystem.TopEndOf, Unknown without the skiers.</summary>
        private byte TopEndOf(Entity baseStation)
        {
            if (m_CarrierSystem == null)
                m_CarrierSystem = World.GetExistingSystemManaged<SkiCarrierSystem>();
            return m_CarrierSystem != null ? m_CarrierSystem.TopEndOf(baseStation) : (byte)LiftTopEnd.Unknown;
        }

        /// <summary>LiftRiderCount.feed: SkiCarrierSystem.FeedOf, Unknown without the skiers, and Unknown for a lift whose area
        /// is closed for the season (not "No riders: no trail or lift leads to its base" on every closed lift in July: a closed lift says
        /// Closed, and the summer tram takes sightseers, not skiers).</summary>
        private byte FeedOf(Entity baseStation)
        {
            if (m_ChargeSystem == null)
                m_ChargeSystem = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            if (m_ChargeSystem != null && m_ChargeSystem.IsSeasonClosedStation(baseStation))
                return (byte)LiftFeed.Unknown;
            if (m_CarrierSystem == null)
                m_CarrierSystem = World.GetExistingSystemManaged<SkiCarrierSystem>();
            return m_CarrierSystem != null ? m_CarrierSystem.FeedOf(baseStation) : (byte)LiftFeed.Unknown;
        }

        /// <summary>RunLive.runEnd: SkiCarrierSystem.EndOf, Unknown without the skiers.</summary>
        private byte RunEndOf(Entity run)
        {
            if (m_CarrierSystem == null)
                m_CarrierSystem = World.GetExistingSystemManaged<SkiCarrierSystem>();
            return m_CarrierSystem != null ? m_CarrierSystem.EndOf(run) : (byte)RunEnd.Unknown;
        }

        private void OnRidersOpen(Entity lift) =>
            Trigger("ridersOpen", new Request { Kind = RequestKind.RidersOpen, Entity = lift });

        private void OnSelectRider(Entity creature) =>
            Trigger("selectRider", new Request { Kind = RequestKind.SelectRider, Entity = creature });

        private void OnSelectSkier(Entity citizen) =>
            Trigger("selectSkier", new Request { Kind = RequestKind.SelectSkier, Entity = citizen });

        private void OnFollowSkier(Entity lift) =>
            Trigger("followSkier", new Request { Kind = RequestKind.FollowSkier, Entity = lift });

        private void OnSetLiftClosed(Entity lift, bool closed) =>
            Trigger("setLiftClosed", new Request { Kind = RequestKind.SetLiftClosed, Entity = lift, Bool = closed });

        private void OnSetLiftSummer(Entity lift, bool open) =>
            Trigger("setLiftSummer", new Request { Kind = RequestKind.SetLiftSummer, Entity = lift, Bool = open });

        /// <summary>A load: no open list, a fresh push (the Close lift choice is the saved SkiLiftService, read every snapshot).</summary>
        private void ResetRiders()
        {
            m_RidersOpen = m_RidersSign = Entity.Null;
            m_RidersWasActive = false;
            m_RidersDirty = true;
            m_RidersSig.Clear();
            m_RiderCounts.Clear();
            m_RiderRows.Clear();
            m_RidersMore = 0;
            m_RidersServiceRev = 0;
        }

        private void ApplyRiders(Request r)
        {
            switch (r.Kind)
            {
                case RequestKind.RidersOpen:
                    m_RidersOpen = r.Entity;
                    m_RidersDirty = true;
                    LastTriggerText = $"ridersOpen {SkiLog.Ent(r.Entity)}";
                    break;
                case RequestKind.SelectRider:
                    ApplySelectRider(r.Entity, r.Source);
                    break;
                case RequestKind.SelectSkier:
                    ApplySelectSkier(r.Entity, r.Source);
                    break;
                case RequestKind.FollowSkier:
                    ApplyFollowSkier(r.Entity, r.Source);
                    break;
                case RequestKind.SetLiftClosed:
                {
                    Entity station = r.Entity;
                    if (!IsBaseStationRow(station))
                    {
                        LastTriggerText = $"setLiftClosed {SkiLog.Ent(station)}: refused, not a lift's base station";
                        Mod.Log.Info($"Hub [riders] Close lift refused for {SkiLog.Ent(station)}: not the base station of a lift{SourceSuffix(r.Source)}");
                        break;
                    }
                    string what = SetLiftCloseRequested(station, r.Bool);
                    m_RidersDirty = true;
                    LastTriggerText = $"setLiftClosed {SkiLog.Ent(station)} {r.Bool}: {what}";
                    Mod.Log.Info($"Hub [riders] Close lift {(r.Bool ? "on" : "off")} at base station {SkiLog.Ent(station)}: {what}{SourceSuffix(r.Source)}");
                    break;
                }
                case RequestKind.SetLiftSummer:
                {
                    MidStationSystem mid = World.GetExistingSystemManaged<MidStationSystem>();
                    bool known = mid != null && mid.UpperBaseOf(r.Entity) != Entity.Null;
                    if (known)
                        mid.SetSummerOpen(r.Entity, r.Bool);
                    LastTriggerText = $"setLiftSummer {SkiLog.Ent(r.Entity)} {r.Bool}" + (known ? "" : ": refused, not the lower lift of a mid station");
                    Mod.Log.Info("Hub [riders] " + LastTriggerText + SourceSuffix(r.Source));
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
                LastTriggerText = $"selectRider {SkiLog.Ent(body)}: refused, gone";
                Mod.Log.Info($"Hub [riders] select refused: {SkiLog.Ent(body)} is gone{SourceSuffix(source)}");
                return;
            }
            m_SelectedInfo.SetSelection(body);
            LastTriggerText = $"selectRider {SkiLog.Ent(body)}: selected";
            Mod.Log.Info($"Hub [riders] selected rider {SkiLog.Ent(body)}{SourceSuffix(source)}");
        }

        /// <summary>A citizen by name, wherever it is: selected, and the game's camera follows it. The camera goes to the citizen's body or to the
        /// building it is in (SelectedInfoUISystem.FilterPositionTarget, 1.7.0f1:852). Without a position the game would deselect it at once and
        /// the camera would follow nothing, so that is refused.</summary>
        private void ApplySelectSkier(Entity citizen, string source)
        {
            int part = -1;
            string refused = !IsAliveInCity(citizen) ? "gone"
                : !SelectedInfoUISystem.TryGetPosition(citizen, EntityManager, ref part, out _, out _, out _, out _) ? "no position" : null;
            LastTriggerText = $"selectSkier {SkiLog.Ent(citizen)}: {(refused == null ? "selected" : "refused, " + refused)}";
            Mod.Log.Info($"Hub [riders] citizen {SkiLog.Ent(citizen)} {(refused == null ? "selected, the camera follows" : "not selected: " + refused)}{SourceSuffix(source)}");
            if (refused != null)
                return;
            m_SelectedInfo.SetSelection(citizen);
            m_SelectedInfo.Focus(citizen);
        }

        /// <summary>A citizen who left the city is Deleted. A dead one stays for a while.</summary>
        private bool IsAliveInCity(Entity citizen) =>
            EntityManager.Live(citizen) && EntityManager.HasComponent<Citizen>(citizen) && !CitizenUtils.IsDead(EntityManager, citizen);

        /// <summary>"Follow a skier" of the picked lift: a random visible rider of that lift (on a chair when any, else held or standing in
        /// line; never one on the way, which is hidden), selected and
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
                LastTriggerText = $"followSkier {SkiLog.Ent(lift)}: refused, not a lift base station";
                Mod.Log.Info($"Hub [riders] follow refused for {SkiLog.Ent(lift)}: not the base station of a lift{SourceSuffix(source)}");
                return;
            }
            var chair = new List<Entity>(32);
            var line = new List<Entity>(32);
            riders.HubRiders(lift, chair, line, line);
            Drop(chair);
            Drop(line);
            int k = LiftRiderRules.PickIndex(chair.Count, line.Count, m_FollowRandom.Next(), out bool fromChairs);
            if (k < 0)
            {
                LastTriggerText = $"followSkier {SkiLog.Ent(lift)}: no rider";
                Mod.Log.Info($"Hub [riders] follow: no rider on lift {SkiLog.Ent(lift)}{SourceSuffix(source)}");
                return;
            }
            Entity body = fromChairs ? chair[k] : line[k];
            m_SelectedInfo.SetSelection(body);
            m_SelectedInfo.Focus(body);
            LastTriggerText = $"followSkier {SkiLog.Ent(lift)}: {SkiLog.Ent(body)}";
            Mod.Log.Info($"Hub [riders] follow {SkiLog.Ent(body)} ({(fromChairs ? "on a chair" : "in line")}; {chair.Count} on chairs, {line.Count} in line " +
                         $"on lift {SkiLog.Ent(lift)}){SourceSuffix(source)}");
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
            SkiRiderSystem rs = RiderSystem;
            if (rs != null && rs.ServiceRevision != m_RidersServiceRev)
            {
                m_RidersServiceRev = rs.ServiceRevision;   // a Close lift / Open lift was applied: the box and the word follow at once
                m_RidersDirty = true;
            }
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

        /// <summary>Counts per base station of the shown area, and the open lift's first ListMax riders. DayCounts and RidersOf walk the
        /// rider table once per call: 2 walks per lift of one area every RefreshFrames frames, plus one HubRiders walk for the open lift.</summary>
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
                if (!l.HasBase || l.Sign != m_RidersSign || HasCount(l.Entity))
                    continue;
                // DayCounts: standing in line, on the carriers, on the way (hidden), skiing down after this lift (on ski carriers). Held
                // riders board first, so they count in the line.
                riders.DayCounts(l.Entity, out int standing, out int carriers, out int way, out int skiing);
                var c = new RiderCount
                {
                    Base = l.Entity,
                    Chair = carriers,
                    Held = riders.RidersOf(l.Entity, CustodyState.Holding),
                    Way = way,
                    Skiing = skiing,
                    Shared = LiftsAtBase(l.Entity),
                    Closed = riders.IsPlayerClosed(l.Entity),
                    Service = riders.ServiceOf(l.Entity),
                    ClosedWhy = riders.ClosedWhyOf(l.Entity),
                    TopEnd = TopEndOf(l.Entity),
                    Feed = riders.IsPlayerClosed(l.Entity) || riders.IsPlayerClosed(l.Top) ? (byte)LiftFeed.Unknown : FeedOf(l.Entity),   // closed by the player: nobody has to reach it
                };
                c.OpensMin = c.ClosedWhy == LiftClosedWhy.Opening ? riders.OpensMinuteOf(l.Entity) : -1;
                c.Line = standing + c.Held;
                c.Grade = LiftRiderRules.Grade(c.Line, l.CapacityPerHour, l.RideTimeS);
                m_RiderCounts.Add(c);
                m_RidersSigNow.Add(c.Base.Index);
                m_RidersSigNow.Add(c.Chair);
                m_RidersSigNow.Add(c.Line);
                m_RidersSigNow.Add(c.Held);
                m_RidersSigNow.Add((int)c.Grade);
                m_RidersSigNow.Add(c.Way);
                m_RidersSigNow.Add(c.Skiing);
                m_RidersSigNow.Add(c.Shared);
                m_RidersSigNow.Add(c.Closed ? 1 : 0);
                m_RidersSigNow.Add((int)c.Service);
                m_RidersSigNow.Add((int)c.ClosedWhy);
                m_RidersSigNow.Add(c.OpensMin);
                m_RidersSigNow.Add(c.TopEnd);
                m_RidersSigNow.Add(c.Feed);
                if (l.Entity == m_RidersOpen)
                    openSeen = true;
            }
            if (!openSeen)
                return;
            m_RiderAll.Clear();
            m_RiderChair.Clear();
            m_RiderHeld.Clear();
            m_RiderLine.Clear();
            riders.HubRiders(m_RidersOpen, m_RiderChair, m_RiderHeld, m_RiderLine);
            CollectRiders(m_RiderChair, CustodyState.Chair);
            CollectRiders(m_RiderHeld, CustodyState.Holding);
            CollectRiders(m_RiderLine, CustodyState.Line);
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
                m_RidersSigNow.Add(m_RiderAll[i].Level);
                m_RidersSigNow.Add(m_RiderAll[i].Flags);
            }
            m_RidersMore = LiftRiderRules.More(m_RiderAll.Count);
            m_RidersSigNow.Add(m_RidersMore);
        }

        /// <summary>The snapshot already counts this base station (two lifts loading at one station share one count, LQ6).</summary>
        private bool HasCount(Entity baseStation)
        {
            foreach (RiderCount c in m_RiderCounts)
                if (c.Base == baseStation)
                    return true;
            return false;
        }

        /// <summary>Lift rows that load at this base station (2 when two lines start at one station: Close lift closes both).</summary>
        private int LiftsAtBase(Entity baseStation)
        {
            int k = 0, n = m_Stats.LiftCount;
            for (int i = 0; i < n; i++)
            {
                LiftStats l = m_Stats.GetLift(i);
                if (l.HasBase && l.Entity == baseStation)
                    k++;
            }
            return k;
        }

        private void CollectRiders(List<Entity> bodies, CustodyState state)
        {
            if (m_CarrierSystem == null)
                m_CarrierSystem = World.GetExistingSystemManaged<SkiCarrierSystem>();
            foreach (Entity body in bodies)
            {
                if (!EntityManager.Exists(body) || EntityManager.HasComponent<Deleted>(body))
                    continue;
                Entity citizen = EntityManager.TryGetComponent(body, out Game.Creatures.Resident res) ? res.m_Citizen : Entity.Null;
                int flags = 0;
                int level = m_CarrierSystem != null ? m_CarrierSystem.LevelOf(body, out flags) : -1;   // the handoff's rule
                m_RiderAll.Add(new RiderRowData { Body = body, Citizen = citizen, State = state, Level = level, Flags = flags });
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
                writer.PropertyName("way");
                writer.Write(c.Way);
                writer.PropertyName("skiing");
                writer.Write(c.Skiing);
                writer.PropertyName("wait");
                writer.Write((int)c.Grade);
                writer.PropertyName("closed");
                writer.Write(c.Closed);
                writer.PropertyName("service");
                writer.Write((int)c.Service);
                writer.PropertyName("closedWhy");   // LIFT_CLOSED_WHY
                writer.Write((int)c.ClosedWhy);
                writer.PropertyName("opensMin");   // the clock minute avalanche control ends, -1 none or unknown
                writer.Write(c.OpensMin);
                writer.PropertyName("shared");
                writer.Write(c.Shared);
                writer.PropertyName("topEnd");   // LIFT_TOP_END, where the lift's top leads for the skiers
                writer.Write((int)c.TopEnd);
                writer.PropertyName("feed");   // LIFT_FEED, why the lift gets riders or not
                writer.Write((int)c.Feed);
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
                writer.PropertyName("level");   // 0..3 Beginner .. Expert, -1 unknown
                writer.Write(r.Level);
                writer.PropertyName("flags");   // RIDER_FLAG bits (1 snowboard, 2 grew up here)
                writer.Write(r.Flags);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("more");
            writer.Write(m_RidersMore);
            writer.TypeEnd();
        }
    }
}
