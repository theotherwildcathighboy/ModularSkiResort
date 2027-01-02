// The old-run conversion. A save from 1.0.x holds painted area runs. At the first 1.1 load this system offers to turn them into spine
// trails and bowls (TrailConvertRules), with a preview, a backup save and a way back. Phases: Preparing, Offer, Saving, Review (the hub
// card, SkiResortHubUISystem.Convert.cs, shows them). SkiConverted on the old area is the only truth for "converted". A guard refuses a
// bulldozer delete of a converted area, so Undo can always restore it. Apply is one frame (atomic). PostTool BEFORE SubElementDeleteSystem
// (Mod.cs), like TrailSystem: the Deleted tags it sets reach SkiGladeCleanupSystem (Modification2) and the prop placer the same frame.
// Game mode only. A one-shot "!!!" disables the system until the next load.
// Engine notes: EngineNotes/TrailConvertSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailConvertSystem : GameSystemBase
    {
        private const string Tag = "Convert";

        /// <summary>Frames a run may wait for its catalog rating before it is planned without a band pin.</summary>
        private const int BandWaitFrames = 900;

        public enum Phase : byte { None = 0, Preparing = 1, Offer = 2, Saving = 3, Review = 4 }

        /// <summary>A row of the card's short list: what needs the player's eye.</summary>
        public struct AttentionRow
        {
            public string Name;
            public byte What;     // 1 lost (refunded), 2 bowl, 3 bowl that loses guns or lights, 4 band kept but the new shape reads another
            public int Refund;
            public byte Band, ShapeBand;
        }

        public const byte RowLost = 1, RowBowl = 2, RowBowlFeatures = 3, RowBand = 4;

        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiRunPropSystem m_RunProps;
        private SkiSnowInjectionSystem m_Injection;
        private TerrainSystem m_Terrain;
        private TimeSystem m_Time;

        private EntityQuery m_RunAreas, m_Converted, m_Husks, m_TreeMembers, m_TrailQuery, m_History;
        private EntityQuery m_ConvertedShown, m_ConvertedDeleted, m_AreaTemps;

        private bool m_Game, m_Disabled, m_LoadPassDone;
        private ErrorLatch m_Error;
        private Phase m_Phase;
        private readonly List<Entity> m_Pending = new List<Entity>();
        private readonly Dictionary<Entity, ConvertPlan> m_Plans = new Dictionary<Entity, ConvertPlan>();
        private readonly List<Entity> m_GonePlans = new List<Entity>();   // scratch of DropGonePlans
        private readonly Dictionary<Entity, OldRun> m_Old = new Dictionary<Entity, OldRun>();
        private readonly Dictionary<Entity, string> m_Names = new Dictionary<Entity, string>();
        private readonly Dictionary<Entity, byte> m_ShapeBand = new Dictionary<Entity, byte>();
        private int m_PrepIndex, m_PrepWait;
        private bool m_ConvertAsked, m_NoBackupOk, m_KeepAsked, m_UndoAsked, m_GuardOff, m_RefusalShown;
        private float m_LastRefusal = -1f, m_LastRefusalOpen = -1f;
        private int m_FrozenDay = -1;

        /// <summary>Bumps whenever anything the card shows changed.</summary>
        public int Revision { get; private set; }
        public Phase CurrentPhase => m_Phase;
        public bool CardOpen { get; private set; }
        public bool BackupFailed { get; private set; }
        public string BackupName { get; private set; } = "";
        public int PrepDone => m_PrepIndex;
        public int PrepTotal => m_Pending.Count;
        public int ReviewRuns { get; private set; }

        /// <summary>The last choice was Undo conversion: the card says the old runs stay out of service until they are converted. Cleared at
        /// the next Convert and at every load.</summary>
        public bool Undone { get; private set; }

        /// <summary>Trails that a load by an older version took away (husks found while no old run waits): the hub shows a notice until the
        /// player dismisses it. 0 = no notice.</summary>
        public int TrailsLost { get; private set; }

        /// <summary>The guard refused a bulldozer click on an old run in the last TrailConvertRules.RefusalNoticeS seconds: the hub shows a
        /// short notice (the click itself gives no sign).</summary>
        public bool RefusalNotice => m_RefusalShown;

        private bool m_OpenHubRequest;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_RunProps = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            ComponentType[] none = { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            m_RunAreas = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<Surface>(), ComponentType.ReadOnly<Node>(),
                    ComponentType.ReadOnly<Geometry>(), ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Common.Owner>() },   // not a building's sub-area surfaces
            });
            m_Converted = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<SkiConverted>() }, None = none });
            m_Husks = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunBinding>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<SkiTrail>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                },
            });
            m_TreeMembers = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunTreeMember>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = none,
            });
            m_TrailQuery = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<SkiTrail>() }, None = none });
            m_History = GetEntityQuery(ComponentType.ReadOnly<SkiResortHistoryMonth>());
            // The guard's three reads. Converted areas that lost Hidden (a tool hover); converted areas that carry Deleted this frame; the
            // area tool's and the bulldozer's temps (Deleted included: ApplyAreasSystem tags the temp too).
            m_ConvertedShown = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiConverted>() },
                None = new[] { ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_ConvertedDeleted = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiConverted>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_AreaTemps = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Area>());
            Mod.Log.Info($"{nameof(TrailConvertSystem)} created (old-run conversion: preview, backup save, keep or undo)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            m_LoadPassDone = false;
            m_Phase = Phase.None;
            m_Pending.Clear();
            m_Plans.Clear();
            m_PlansRevision++;
            m_Old.Clear();
            m_Names.Clear();
            m_ShapeBand.Clear();
            m_PrepIndex = m_PrepWait = 0;
            m_ConvertAsked = m_NoBackupOk = m_KeepAsked = m_UndoAsked = m_GuardOff = false;
            Undone = false;
            TrailsLost = 0;
            m_RefusalShown = false;
            m_LastRefusal = m_LastRefusalOpen = -1f;
            BackupFailed = false;
            BackupName = "";
            CardOpen = false;
            ReviewRuns = 0;
            m_FrozenDay = -1;
            ResetBackup();
            m_Trails.SetFrozen(null);
            Revision++;
        }

        // ------------------------------------------------------------------------------------------------------------ hub requests

        /// <summary>The card's Convert. A second press after a failed backup converts without one.</summary>
        internal void RequestConvert(string source)
        {
            if (m_Phase != Phase.Offer)
                return;
            m_ConvertAsked = true;
            m_NoBackupOk = BackupFailed;
            Mod.Log.Info($"{Tag} [convert] asked{(BackupFailed ? " again after a failed backup: no backup this time" : "")} ({source})");
        }

        /// <summary>The card's Keep trails. A flag only: the hub calls this in UIUpdate, after ModificationSystem, so a Deleted tag set here
        /// would never reach the area search tree (gate UIPHASEDEL). OnUpdate (PostTool) applies it next frame.</summary>
        internal void RequestKeep(string source)
        {
            if (m_Phase != Phase.Review)
                return;
            m_KeepAsked = true;
            m_UndoAsked = false;
            Mod.Log.Info($"{Tag} [keep] asked ({source})");
        }

        /// <summary>The card's Undo conversion. A flag only, like RequestKeep.</summary>
        internal void RequestUndo(string source)
        {
            if (m_Phase != Phase.Review)
                return;
            m_UndoAsked = true;
            m_KeepAsked = false;
            Mod.Log.Info($"{Tag} [undo] asked ({source})");
        }

        internal void SetCard(bool open, string source)
        {
            if (!open && TrailsLost > 0)
            {
                // The trails-lost notice's Dismiss shares this trigger (the notice shows with the card closed)
                SkiNewsSystem.Current?.NoteTrailsLost(TrailsLost);
                TrailsLost = 0;
                Revision++;
                Mod.Log.Info($"{Tag} [notice] trails-lost notice dismissed ({source})");
            }
            if (CardOpen == open)
                return;
            CardOpen = open;
            Revision++;
            Mod.Log.Info($"{Tag} [card] {(open ? "open" : "closed")} ({source})");
        }

        /// <summary>True once after the load pass found work: the hub opens itself (the choice is forced into view).</summary>
        internal bool TakeOpenHubRequest()
        {
            bool r = m_OpenHubRequest;
            m_OpenHubRequest = false;
            return r;
        }

        // ------------------------------------------------------------------------------------------------------------ update

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailConvertSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game)
                return;
            if (m_LoadPassDone && !m_GuardOff)
            {
                try
                {
                    Guard();
                    TickRefusalNotice();
                }
                catch (Exception e)
                {
                    m_GuardOff = true;
                    Mod.Log.Error($"!!! {nameof(TrailConvertSystem)} guard EXCEPTION: converted areas are not protected from the bulldozer until " +
                                  $"the next load. Please report this stack:\n{e}");
                }
            }
            if (m_Disabled)
                return;
            try
            {
                if (!m_LoadPassDone)
                {
                    if (!m_Ownership.PrefabSetsReady)
                        return;
                    LoadPass();
                    m_LoadPassDone = true;
                    return;
                }
                switch (m_Phase)
                {
                    case Phase.Preparing:
                        PrepareOne();
                        break;
                    case Phase.Offer:
                        DropGoneRuns();
                        if (m_Phase != Phase.Offer)
                            break;
                        if (m_ConvertAsked)
                        {
                            m_ConvertAsked = false;
                            if (m_NoBackupOk)
                                Apply("no backup");
                            else
                                StartBackup();
                        }
                        break;
                    case Phase.Saving:
                        PollBackup();
                        break;
                    case Phase.Review:
                        RecountReview();
                        if (m_Phase != Phase.Review)
                            break;
                        if (m_KeepAsked)
                        {
                            m_KeepAsked = false;
                            Keep("card");
                        }
                        else if (m_UndoAsked)
                        {
                            m_UndoAsked = false;
                            UndoConversion("card");
                        }
                        break;
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                // The card must not stay on a phase that can no longer move: close it, unfreeze the waiting runs (they score again; the
                // offer comes back at the next load). Converted areas stay converted (SkiConverted is saved) and the guard still runs.
                m_Phase = Phase.None;
                CardOpen = false;
                m_ConvertAsked = m_KeepAsked = m_UndoAsked = false;
                m_Trails.SetFrozen(null);
                Revision++;
                m_Error.Fail(nameof(TrailConvertSystem), ": the old-run conversion is off until the next load. The card is closed, " +
                                                         "waiting old runs are back in service, converted ones stay converted. Please " +
                                                         "report this stack", e);
            }
        }

        // ------------------------------------------------------------------------------------------------------------ guard

        /// <summary>Every frame in PostTool: refuse the bulldozer on a converted area, release the trails of a converted area deleted any
        /// other way, and put Hidden back on converted areas that a tool hover uncovered (file header).</summary>
        private void Guard()
        {
            if (!m_ConvertedDeleted.IsEmptyIgnoreFilter)
            {
                var refuse = new HashSet<Entity>();
                if (!m_AreaTemps.IsEmptyIgnoreFilter)
                {
                    using (NativeArray<Temp> temps = m_AreaTemps.ToComponentDataArray<Temp>(Allocator.Temp))
                    {
                        for (int i = 0; i < temps.Length; i++)
                        {
                            Temp t = temps[i];
                            if (TrailConvertRules.RefusesDelete(t.m_Original != Entity.Null && EntityManager.HasComponent<SkiConverted>(t.m_Original),
                                    (t.m_Flags & TempFlags.Delete) != 0, (t.m_Flags & TempFlags.Replace) != 0))
                                refuse.Add(t.m_Original);
                        }
                    }
                }
                int refused = 0, released = 0, gone = 0;
                Dictionary<Entity, List<Entity>> bySource = null;
                using (NativeArray<Entity> del = m_ConvertedDeleted.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < del.Length; i++)
                    {
                        Entity area = del[i];
                        if (refuse.Contains(area))
                        {
                            EntityManager.RemoveComponent<Deleted>(area);
                            refused++;
                            continue;
                        }
                        bySource = bySource ?? TrailsBySource();
                        if (bySource.TryGetValue(area, out List<Entity> trails))
                        {
                            Entity group = GroupOf(area, trails);
                            foreach (Entity t in trails)
                            {
                                m_Trails.ReleaseSource(t, group);
                                released++;
                            }
                        }
                        gone++;
                    }
                }
                // The same click deleted a trail on the old run: that was the player's aim, and the run stays as it is
                if (refused > 0 && !World.GetOrCreateSystemManaged<TrailBulldozeSystem>().JustDeleted)
                {
                    float now = UnityEngine.Time.realtimeSinceStartup;
                    bool open = TrailConvertRules.RefusalOpensHub(now, m_LastRefusalOpen);
                    if (open)
                    {
                        m_LastRefusalOpen = now;
                        m_OpenHubRequest = true;
                    }
                    if (!m_RefusalShown)
                        Mod.Log.Info($"{Tag} [guard] bulldozer refused on {refused} converted old run(s): they stay until Keep trails or Undo; " +
                                     $"hub notice{(open ? ", hub opened" : "")}");
                    m_LastRefusal = now;
                }
                if (gone > 0)
                {
                    Mod.Log.Info($"{Tag} [guard] {gone} converted old run(s) deleted outside the card: {released} trail(s) are the player's now");
                    ReviewRuns = m_Converted.CalculateEntityCount();
                    Revision++;
                    if (ReviewRuns == 0 && m_Phase == Phase.Review)
                    {
                        CollectPending();
                        NextPhase("converted runs deleted");
                    }
                }
            }
            if (!m_ConvertedShown.IsEmptyIgnoreFilter)
            {
                using (NativeArray<Entity> shown = m_ConvertedShown.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < shown.Length; i++)
                    {
                        EntityManager.AddComponent<Hidden>(shown[i]);
                        EntityManager.AddComponent<BatchesUpdated>(shown[i]);
                    }
                }
            }
        }

        /// <summary>The refusal notice's window (TrailConvertRules.RefusalShown): the card's Revision moves only when it starts or ends.</summary>
        private void TickRefusalNotice()
        {
            bool shown = TrailConvertRules.RefusalShown(UnityEngine.Time.realtimeSinceStartup, m_LastRefusal);
            if (shown == m_RefusalShown)
                return;
            m_RefusalShown = shown;
            Revision++;
        }

        /// <summary>Review: the converted areas counted every frame. A delete in a later phase (the Welcome Sign cascade in Modification2)
        /// is past the guard, so the count is the only sign. On a change: the card's count moves, trail sources that no longer exist are
        /// cleared, and with none left the phase moves on.</summary>
        private void RecountReview()
        {
            int n = m_Converted.CalculateEntityCount();
            if (n == ReviewRuns)
                return;
            int cleared = 0;
            using (NativeArray<Entity> trails = m_TrailQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < trails.Length; i++)
                {
                    Entity src = EntityManager.GetComponentData<SkiTrail>(trails[i]).m_Source;
                    if (src != Entity.Null && !EntityManager.Exists(src))
                    {
                        m_Trails.ClearSource(trails[i]);
                        cleared++;
                    }
                }
            }
            Mod.Log.Info($"{Tag} [review] converted old run(s) {ReviewRuns} -> {n} (deleted outside the card); {cleared} trail source link(s) cleared");
            ReviewRuns = n;
            Revision++;
            if (n == 0)
            {
                CollectPending();
                NextPhase("converted runs gone");
                if (m_Phase == Phase.None)
                    CardOpen = false;
            }
        }

        /// <summary>The trail group of a converted network (scored as one run): the area's first trail (SkiConverted.m_Trail) when it is
        /// one of the trails, else the lowest index. Null for a single trail.</summary>
        private Entity GroupOf(Entity area, List<Entity> trails)
        {
            if (trails.Count < 2)
                return Entity.Null;
            if (EntityManager.TryGetComponent(area, out SkiConverted c) && c.m_Trail != Entity.Null && trails.Contains(c.m_Trail))
                return c.m_Trail;
            return trails[0];
        }

        // ------------------------------------------------------------------------------------------------------------ load

        private void LoadPass()
        {
            int husks = RemoveHusks();
            int stale = 0, cleared = 0;
            using (NativeArray<Entity> trails = m_TrailQuery.ToEntityArray(Allocator.Temp))
            {
                var staleList = new NativeList<Entity>(4, Allocator.Temp);
                for (int i = 0; i < trails.Length; i++)
                {
                    SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trails[i]);
                    bool set = t.m_Source != Entity.Null;
                    bool exists = set && EntityManager.Exists(t.m_Source) && !EntityManager.HasComponent<Deleted>(t.m_Source);
                    bool ours = exists && IsOurRunArea(t.m_Source);
                    if (TrailConvertRules.IsStaleTrail(set, exists, ours, ours && EntityManager.HasComponent<SkiConverted>(t.m_Source)))
                        staleList.Add(trails[i]);
                    else if (TrailConvertRules.IsOrphanSource(set, exists, ours))
                    {
                        m_Trails.ClearSource(trails[i]);
                        cleared++;
                    }
                }
                if (staleList.Length > 0)
                {
                    RetagMembersOfTrails(staleList.AsArray());
                    m_Trails.DeleteConverted(staleList.AsArray(), "stale conversion");
                    stale = staleList.Length;
                }
                staleList.Dispose();
            }

            int hidden = 0;
            using (NativeArray<Entity> conv = m_Converted.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < conv.Length; i++)
                {
                    if (!EntityManager.HasComponent<Hidden>(conv[i]))
                    {
                        EntityManager.AddComponent<Hidden>(conv[i]);
                        EntityManager.AddComponent<BatchesUpdated>(conv[i]);
                    }
                    m_RunProps.Replan(conv[i]);
                    hidden++;
                }
            }
            ReviewRuns = hidden;
            CollectPending();
            // Trails that a load by an older version took away: the husks are what is left of them. With old runs waiting, the offer
            // covers it (the runs come back as trails); without, the player gets a notice (the trails are gone for good).
            if (husks > 0 && m_Pending.Count == 0 && hidden == 0)
            {
                TrailsLost = husks;
                m_OpenHubRequest = true;
                Mod.Log.Info($"{Tag} [notice] {husks} trail(s) were lost in a load by an older version; the hub shows a notice");
            }
            Mod.Log.Info($"{Tag} [load] {m_Pending.Count} old run(s) wait for conversion, {hidden} converted run(s) hidden until Keep trails or " +
                         $"Undo; {husks} husk(s) removed, {stale} stale trail(s) of an undone conversion deleted, {cleared} trail source link(s) " +
                         "cleared");
            NextPhase("load");
            if (m_Phase != Phase.None)
            {
                CardOpen = true;
                m_OpenHubRequest = true;
                LogIncomeAtRisk();
            }
        }

        /// <summary>The phase after a load or a choice: hidden areas first (Review), then pending runs (Preparing), else nothing.</summary>
        private void NextPhase(string why)
        {
            if (ReviewRuns > 0)
                m_Phase = Phase.Review;
            else if (m_Pending.Count > 0)
            {
                m_Phase = Phase.Preparing;
                m_PrepIndex = 0;
                m_PrepWait = 0;
                m_Plans.Clear();
                m_PlansRevision++;
                m_Old.Clear();
            }
            else
                m_Phase = Phase.None;
            m_Trails.SetFrozen(m_Phase == Phase.None ? null : FrozenOf(m_Pending));
            if (m_Phase != Phase.None && m_FrozenDay < 0)
                m_FrozenDay = Today();
            Revision++;
            Mod.Log.Info($"{Tag} [phase] {m_Phase} ({why}); {m_Trails.FrozenCount} old run(s) frozen");
        }

        /// <summary>The pending runs that freeze (TrailConvertRules.Freezes): every one but the cat tracks, which keep supplying their lodges
        /// while the card waits.</summary>
        private List<Entity> FrozenOf(List<Entity> pending)
        {
            var frozen = new List<Entity>(pending.Count);
            foreach (Entity a in pending)
            {
                if (!EntityManager.Exists(a) || !EntityManager.TryGetComponent(a, out PrefabRef pr))
                    continue;
                int kind = m_Ownership.KindOf(pr.m_Prefab);
                if (kind < 0 || TrailConvertRules.Freezes(m_RunProps.FeaturesOf(a, kind)))
                    frozen.Add(a);
            }
            return frozen;
        }

        private void CollectPending()
        {
            m_Pending.Clear();
            using (NativeArray<Entity> areas = m_RunAreas.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    Entity a = areas[i];
                    bool era = EntityManager.TryGetComponent(a, out SkiRulesStamp st) && (st.m_Flags & SkiRulesLevel.FlagTrailEra) != 0;
                    if (TrailConvertRules.IsPending(IsOurRunArea(a), EntityManager.HasComponent<SkiConverted>(a), false, false, era))
                        m_Pending.Add(a);
                }
            }
            // A stable order (top of the run first, then entity) so the preview and the log read the same on every load
            m_Pending.Sort((x, y) => x.Index.CompareTo(y.Index));
        }

        /// <summary>A top-level area of one of our run prefabs (the pending rule and the stale-trail rule).</summary>
        private bool IsOurRunArea(Entity e) =>
            EntityManager.HasComponent<Area>(e) && EntityManager.TryGetComponent(e, out PrefabRef pr) && m_Ownership.KindOf(pr.m_Prefab) >= 0 &&
            !EntityManager.HasComponent<Owner>(e);

        private int RemoveHusks()
        {
            if (m_Husks.IsEmptyIgnoreFilter)
                return 0;
            using (NativeArray<Entity> husks = m_Husks.ToEntityArray(Allocator.Temp))
            {
                var set = new HashSet<Entity>();
                for (int i = 0; i < husks.Length; i++)
                    if (!EntityManager.HasComponent<PrefabRef>(husks[i]))   // a husk is prefab-less (a trail was); never a vanilla object
                        set.Add(husks[i]);
                if (set.Count == 0)
                    return 0;
                // Their glade trees: to the old run area that holds the tree (a 1.0.x run painted there), else they stay tagged to the husk
                // and the glade cleanup strips the tag once the husk is gone (the tree stays).
                List<float2[]> rings = null;
                List<Entity> ringAreas = null;
                int moved = 0;
                using (NativeArray<Entity> members = m_TreeMembers.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < members.Length; i++)
                    {
                        SkiRunTreeMember m = EntityManager.GetComponentData<SkiRunTreeMember>(members[i]);
                        if (!set.Contains(m.m_Run))
                            continue;
                        if (rings == null)
                            AreaRings(out rings, out ringAreas);
                        float2 p = EntityManager.GetComponentData<Game.Objects.Transform>(members[i]).m_Position.xz;
                        for (int k = 0; k < rings.Count; k++)
                        {
                            if (!ConvertGeo.Inside(p, rings[k]))
                                continue;
                            m.m_Run = ringAreas[k];   // spare rule: only the run link changes
                            EntityManager.SetComponentData(members[i], m);
                            moved++;
                            break;
                        }
                    }
                }
                var arr = new NativeArray<Entity>(set.Count, Allocator.Temp);
                int j = 0;
                foreach (Entity e in set)
                    arr[j++] = e;
                EntityManager.AddComponent<Deleted>(arr);
                arr.Dispose();
                Mod.Log.Info($"{Tag} [husks] {set.Count} husk(s) deleted; {moved} glade tree(s) moved to the old run that holds them");
                return set.Count;
            }
        }

        private void AreaRings(out List<float2[]> rings, out List<Entity> owners)
        {
            rings = new List<float2[]>();
            owners = new List<Entity>();
            using (NativeArray<Entity> areas = m_RunAreas.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    if (m_Ownership.KindOf(EntityManager.GetComponentData<PrefabRef>(areas[i]).m_Prefab) < 0)
                        continue;
                    rings.Add(RingOf(areas[i]));
                    owners.Add(areas[i]);
                }
            }
        }

        private float2[] RingOf(Entity area)
        {
            DynamicBuffer<Node> nodes = EntityManager.GetBuffer<Node>(area, isReadOnly: true);
            var ring = new float2[nodes.Length];
            for (int k = 0; k < ring.Length; k++)
                ring[k] = nodes[k].m_Position.xz;
            return ring;
        }

        // ------------------------------------------------------------------------------------------------------------ preview

        private void PrepareOne()
        {
            if (m_PrepIndex >= m_Pending.Count)
            {
                JoinLooseEnds();
                m_Phase = Phase.Offer;
                Revision++;
                LogPlanTotals();
                return;
            }
            Entity area = m_Pending[m_PrepIndex];
            if (!EntityManager.Exists(area) || EntityManager.HasComponent<Deleted>(area))
            {
                m_PrepIndex++;
                Revision++;
                return;
            }
            byte band = 0;
            if (m_Catalog.TryGetRating(area, out byte _, out sbyte b, out float _, out float _) && b >= (sbyte)SlopeBand.Green && b <= (sbyte)SlopeBand.DoubleBlack)
                band = (byte)b;
            else if (++m_PrepWait < BandWaitFrames && !m_Catalog.TryGetRating(area, out byte _, out sbyte _, out float _, out float _))
                return;   // the catalog has not rated it yet: wait (a pinned band needs it)
            m_PrepWait = 0;
            OldRun old = ReadOld(area, band);
            ConvertPlan plan = TrailConvertRules.Plan(old, HeightFunc());
            m_Old[area] = old;
            m_Plans[area] = plan;
            m_PlansRevision++;
            m_Names[area] = m_Catalog.TryGetRow(area, out SkiRunCatalogSystem.RunRow row) && !string.IsNullOrEmpty(row.Name) ? row.Name : "Trail " + area.Index;
            m_PrepIndex++;
            Revision++;
            Mod.Log.Info($"{Tag} [plan] {SkiLog.Ent(area)} \"{m_Names[area]}\" kind {old.Kind}: {plan.Class}" +
                         (plan.Class == ConvertClass.Lost ? $" ({plan.Why}: {plan.Detail}), refund {plan.Refund}" : $", {plan.Trails.Count} trail(s)") +
                         $"; area err {plan.Match.AreaErr:P1}, XOR {plan.Match.Xor:P1}, Hausdorff {plan.Match.HausdorffM:F1} m, aspect {plan.Aspect:F1}" +
                         $", band {(band == 0 ? "none" : ((SlopeBand)band).ToString())}, paid {old.PaidAmount}");
        }

        /// <summary>The planned trails' loose ends join a trail their corridor touches (TrailConvertRules.JoinLooseEnds), before the preview
        /// shows them, so the player sees every join before choosing. A run planned again at Apply keeps its own ends as fitted.</summary>
        private void JoinLooseEnds()
        {
            m_PlansRevision++;   // the joins edit the plans' trails in place
            var plans = new List<ConvertPlan>();
            foreach (Entity area in m_Pending)
                if (m_Plans.TryGetValue(area, out ConvertPlan p))
                    plans.Add(p);
            var built = new List<TrailShape>();
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            for (int i = 0; i < trails.Count; i++)
                if (trails[i].Trail.m_Kind != TrailRules.TrailBowl && trails[i].Shape != null)
                    built.Add(trails[i].Shape);
            int joined = TrailConvertRules.JoinLooseEnds(plans, built);
            Mod.Log.Info($"{Tag} [plan] {joined} loose trail end(s) joined to a trail their corridor touches (both half widths + " +
                         $"{TrailEditRules.TouchMarginM:F0} m), shown in the preview; {plans.Count} run(s), {built.Count} built trail(s)");
        }

        /// <summary>Offer: the old runs that were deleted since the preview leave the list, so the card and the map preview follow at once. With
        /// none left there is nothing to choose: the card closes.</summary>
        private void DropGoneRuns()
        {
            int before = m_Pending.Count;
            for (int i = before - 1; i >= 0; i--)
                if (!EntityManager.Exists(m_Pending[i]) || EntityManager.HasComponent<Deleted>(m_Pending[i]))
                    m_Pending.RemoveAt(i);
            if (m_Pending.Count == before)
                return;
            DropGonePlans();
            Revision++;
            Mod.Log.Info($"{Tag} [offer] old run(s) waiting {before} -> {m_Pending.Count} (deleted before the conversion)");
            if (m_Pending.Count > 0)
                return;
            m_ConvertAsked = false;
            m_FrozenDay = -1;
            NextPhase("old runs deleted");
            CardOpen = false;
        }

        private OldRun ReadOld(Entity area, byte band)
        {
            int kind = m_Ownership.KindOf(EntityManager.GetComponentData<PrefabRef>(area).m_Prefab);
            var old = new OldRun
            {
                Id = area.Index,
                Ring = RingOf(area),
                Kind = kind,
                Features = m_RunProps.FeaturesOf(area, kind),
                Band = band,
                // The run's prop spacing, carried into its trails (the hub slider's value, else the kind's default)
                GunSpacingM = RunPropPlacerRules.DefaultGunSpacing(kind),
                LightSpacingM = RunPropPlacerRules.DefaultLightSpacing(kind),
            };
            if (EntityManager.TryGetComponent(area, out SkiRunPropSettings props))
            {
                old.GunSpacingM = props.m_GunSpacingM;
                old.LightSpacingM = props.m_LightSpacingM;
            }
            if (EntityManager.TryGetComponent(area, out SkiRunBinding bind))
            {
                old.HasBinding = true;
                old.BindingFlags = bind.m_Flags;
                old.PaidAmount = Math.Max(0, bind.m_PaidAmount);
            }
            if (EntityManager.TryGetComponent(area, out SkiTrackPack pack))
            {
                old.PackDepthMm = pack.m_DepthMm;
                old.PackOpen = (pack.m_Flags & SkiTrackPack.FlagOpen) != 0;
            }
            return old;
        }

        private Func<float2, float> HeightFunc()
        {
            TerrainHeightData hd = m_Terrain.GetHeightData(true);
            if (!hd.isCreated)
                return null;
            return p =>
            {
                TerrainHeightData h = hd;
                return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
            };
        }

        // ------------------------------------------------------------------------------------------------------------ apply

        private void Apply(string why)
        {
            var members = MembersByRun();
            int day = Today();
            int areas = 0, trails = 0, lost = 0, refusedBowls = 0, retagged = 0, replanned = 0;
            Undone = false;
            foreach (Entity area in m_Pending)
            {
                if (!m_Plans.TryGetValue(area, out ConvertPlan plan) || !EntityManager.Exists(area) || EntityManager.HasComponent<Deleted>(area) ||
                    EntityManager.HasComponent<SkiConverted>(area))
                    continue;
                OldRun old = m_Old[area];
                // The plan is from Preparing. The player may have edited the area, toggled a feature or paid since: read it again and
                // re-plan on any difference (the trails must match the area as it is now, not as it was at the preview).
                byte bandNow = m_Catalog.TryGetRating(area, out byte _, out sbyte bn, out float _, out float _) && bn >= (sbyte)SlopeBand.Green &&
                               bn <= (sbyte)SlopeBand.DoubleBlack ? (byte)bn : old.Band;
                OldRun now = ReadOld(area, bandNow);
                if (!TrailConvertRules.SameInput(old, now))
                {
                    ConvertPlan fresh = TrailConvertRules.Plan(now, HeightFunc());
                    Mod.Log.Info($"{Tag} [apply] {SkiLog.Ent(area)}: the run changed since the preview; planned again: {plan.Class} -> " +
                                 $"{fresh.Class}");
                    plan = fresh;
                    m_Plans[area] = plan;
                    m_PlansRevision++;
                    replanned++;
                }
                old = now;   // the snow pack is read fresh in any case
                m_Old[area] = old;
                bool hasBinding = EntityManager.TryGetComponent(area, out SkiRunBinding bind);
                var made = new List<Entity>();
                byte shapeBand = 0;
                if (plan.Class != ConvertClass.Lost)
                {
                    Func<float2, int> depth = DepthFor(area, old);
                    bool open = TrailConvertRules.IsCatTrack(old) && old.PackOpen;
                    for (int i = 0; i < plan.Trails.Count; i++)
                    {
                        Entity e = m_Trails.CreateConverted(plan.Trails[i], area, i == 0, bind, hasBinding, day, depth, open, out string refusal,
                            out SlopeBand rb);
                        if (e == Entity.Null)
                        {
                            Mod.Log.Info($"{Tag} [apply] {SkiLog.Ent(area)}: trail {i} refused ({refusal}); the run is lost instead");
                            if (made.Count > 0)
                            {
                                using (var arr = new NativeArray<Entity>(made.ToArray(), Allocator.Temp))
                                    m_Trails.DeleteConverted(arr, "conversion refused");
                                made.Clear();
                            }
                            TrailConvertRules.LoseAtApply(plan, old, refusal);
                            refusedBowls++;
                            break;
                        }
                        if (i == 0)
                            shapeBand = (byte)rb;
                        made.Add(e);
                    }
                    if (made.Count > 0 && members.TryGetValue(area, out List<Entity> trees))
                        retagged += Retag(trees, plan, made);
                }
                if (plan.Class == ConvertClass.Lost)
                    lost++;
                EntityManager.AddComponentData(area, SkiConverted.New(plan.Class, made.Count > 0 ? made[0] : Entity.Null)); // SPARE-OK: once per area, guarded by HasComponent
                EntityManager.AddComponent<Hidden>(area);
                EntityManager.AddComponent<BatchesUpdated>(area);
                m_RunProps.Replan(area);
                m_ShapeBand[area] = shapeBand;
                trails += made.Count;
                areas++;
            }
            m_Trails.ClearUndoForConversion("conversion");
            ReviewRuns = areas;
            m_Pending.Clear();
            BackupFailed = false;
            Mod.Log.Info($"{Tag} [apply] {areas} old run(s) converted ({why}): {trails} trail(s), {lost} lost ({refusedBowls} refused by the bowl " +
                         $"rules at apply), {replanned} planned again (changed since the preview), {retagged} glade tree(s) moved to their " +
                         "trails; old areas out of service until Keep trails or Undo");
            NextPhase("converted");
        }

        private Func<float2, int> DepthFor(Entity area, OldRun old)
        {
            if (TrailConvertRules.IsCatTrack(old))
            {
                int d = Math.Max(0, old.PackDepthMm);
                return _ => d;
            }
            if (!old.Features.Groomed)
                return null;   // a natural piste or a bowl has no made pack; its snow is the grid's
            SkiSnowInjectionSystem inj = m_Injection;
            return p => inj.TrySampleDepthM(p, out float m) && m > 0f ? (int)math.round(m * 1000f) : 0;
        }

        /// <summary>The glade trees of the run whose m_Run is an old area: area -> members.</summary>
        private Dictionary<Entity, List<Entity>> MembersByRun()
        {
            var d = new Dictionary<Entity, List<Entity>>();
            using (NativeArray<Entity> members = m_TreeMembers.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    Entity run = EntityManager.GetComponentData<SkiRunTreeMember>(members[i]).m_Run;
                    if (run == Entity.Null)
                        continue;
                    if (!d.TryGetValue(run, out List<Entity> l))
                        d[run] = l = new List<Entity>();
                    l.Add(members[i]);
                }
            }
            return d;
        }

        private int Retag(List<Entity> trees, ConvertPlan plan, List<Entity> made)
        {
            int n = 0;
            foreach (Entity tree in trees)
            {
                float2 p = EntityManager.GetComponentData<Game.Objects.Transform>(tree).m_Position.xz;
                int k = TrailConvertRules.RetagIndex(plan, p);
                if (k < 0 || k >= made.Count)
                    continue;
                SkiRunTreeMember m = EntityManager.GetComponentData<SkiRunTreeMember>(tree);
                m.m_Run = made[k];   // spare rule: only the run link changes
                EntityManager.SetComponentData(tree, m);
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------------------------------------------------ keep / undo

        private void Keep(string source)
        {
            Dictionary<Entity, List<Entity>> bySource = TrailsBySource();
            int refund = 0, deleted = 0, released = 0;
            var del = new NativeList<Entity>(8, Allocator.Temp);
            using (NativeArray<Entity> conv = m_Converted.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < conv.Length; i++)
                {
                    Entity area = conv[i];
                    SkiConverted c = EntityManager.GetComponentData<SkiConverted>(area);
                    if (bySource.TryGetValue(area, out List<Entity> trails))
                    {
                        Entity group = GroupOf(area, trails);
                        foreach (Entity t in trails)
                        {
                            m_Trails.ReleaseSource(t, group);
                            released++;
                        }
                    }
                    if (c.Class == ConvertClass.Lost && EntityManager.TryGetComponent(area, out SkiRunBinding b) && b.m_PaidAmount > 0)
                        refund += b.m_PaidAmount;
                    del.Add(area);
                }
                // The mark goes with the delete: the guard must not take these areas for converted runs deleted outside the card
                for (int i = 0; i < del.Length; i++)
                {
                    EntityManager.RemoveComponent<SkiConverted>(del[i]);
                }
            }
            DeleteAreas(del);
            deleted = del.Length;
            del.Dispose();
            if (refund > 0)
                m_Trails.BookConversion(refund);
            m_Trails.ClearUndoForConversion("keep trails");
            ReviewRuns = 0;
            Mod.Log.Info($"{Tag} [keep] {deleted} old run area(s) deleted, {released} trail(s) are the player's now (m_Source cleared), lost runs " +
                         $"refunded {refund}; frozen {FrozenDays()} day(s) ({source})");
            m_FrozenDay = -1;
            CollectPending();
            NextPhase("keep trails");
            if (m_Phase == Phase.None)
                CardOpen = false;
        }

        private void UndoConversion(string source)
        {
            Dictionary<Entity, List<Entity>> bySource = TrailsBySource();
            long back = 0;
            int deletedTrails = 0, retagged = 0;
            var toDelete = new NativeList<Entity>(8, Allocator.Temp);
            using (NativeArray<Entity> conv = m_Converted.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < conv.Length; i++)
                {
                    Entity area = conv[i];
                    // Every converted area books, also one whose trails are all gone: the area comes back with its old fee, so the city
                    // gets back what was paid on the trails since and pays back refunds it already had (TrailConvertRules.UndoBooking).
                    ConvertClass cls = EntityManager.GetComponentData<SkiConverted>(area).Class;
                    int oldPaid = EntityManager.TryGetComponent(area, out SkiRunBinding b) ? Math.Max(0, b.m_PaidAmount) : 0;
                    int paid = 0;
                    if (bySource.TryGetValue(area, out List<Entity> trails))
                    {
                        foreach (Entity t in trails)
                        {
                            paid += Math.Max(0, EntityManager.GetComponentData<SkiTrail>(t).m_Paid);
                            toDelete.Add(t);
                        }
                        retagged += RetagMembersTo(trails, area);
                    }
                    back += TrailConvertRules.UndoBooking(cls, oldPaid, paid);
                    EntityManager.RemoveComponent<SkiConverted>(area);
                    EntityManager.RemoveComponent<Hidden>(area);
                    EntityManager.AddComponent<BatchesUpdated>(area);
                    m_RunProps.Replan(area);
                }
            }
            if (toDelete.Length > 0)
                m_Trails.DeleteConverted(toDelete.AsArray(), "undo conversion");
            deletedTrails = toDelete.Length;
            toDelete.Dispose();
            int booked = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, back));
            if (booked != 0)
                m_Trails.BookConversion(booked);
            m_Trails.ClearUndoForConversion("undo conversion");
            ReviewRuns = 0;
            Undone = true;
            Mod.Log.Info($"{Tag} [undo] {deletedTrails} trail(s) deleted, {retagged} glade tree(s) back on their old runs, money booked {booked} " +
                         $"(signed: trails paid since minus the old fees); the old runs are back, out of service until converted ({source})");
            CollectPending();
            NextPhase("undo conversion");
        }

        private Dictionary<Entity, List<Entity>> TrailsBySource()
        {
            var d = new Dictionary<Entity, List<Entity>>();
            using (NativeArray<Entity> trails = m_TrailQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < trails.Length; i++)
                {
                    Entity src = EntityManager.GetComponentData<SkiTrail>(trails[i]).m_Source;
                    if (src == Entity.Null)
                        continue;
                    if (!d.TryGetValue(src, out List<Entity> l))
                        d[src] = l = new List<Entity>();
                    l.Add(trails[i]);
                }
            }
            foreach (List<Entity> l in d.Values)
                l.Sort((x, y) => x.Index.CompareTo(y.Index));   // creation order: the first trail is the old run's main spine
            return d;
        }

        /// <summary>Glade trees on these trails go back to the area (Undo, and a stale conversion at load).</summary>
        private int RetagMembersTo(List<Entity> trails, Entity area)
        {
            var set = new HashSet<Entity>(trails);
            int n = 0;
            using (NativeArray<Entity> members = m_TreeMembers.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    SkiRunTreeMember m = EntityManager.GetComponentData<SkiRunTreeMember>(members[i]);
                    if (!set.Contains(m.m_Run))
                        continue;
                    m.m_Run = area;
                    EntityManager.SetComponentData(members[i], m);
                    n++;
                }
            }
            return n;
        }

        private void RetagMembersOfTrails(NativeArray<Entity> trails)
        {
            var byArea = new Dictionary<Entity, List<Entity>>();
            for (int i = 0; i < trails.Length; i++)
            {
                Entity src = EntityManager.GetComponentData<SkiTrail>(trails[i]).m_Source;
                if (!byArea.TryGetValue(src, out List<Entity> l))
                    byArea[src] = l = new List<Entity>();
                l.Add(trails[i]);
            }
            foreach (KeyValuePair<Entity, List<Entity>> kv in byArea)
                RetagMembersTo(kv.Value, kv.Key);
        }

        /// <summary>The vanilla delete of a top-level object, one entity at a time (RunAreaEmit.DeleteLikeBulldozer).</summary>
        private void DeleteAreas(NativeList<Entity> areas)
        {
            for (int i = 0; i < areas.Length; i++)
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, areas[i]);
        }

        // ------------------------------------------------------------------------------------------------------------ reads for the card

        /// <summary>An old run that the bulldozer deleted after the preview has no plan any more: the card counts the runs that exist.</summary>
        private void DropGonePlans()
        {
            m_GonePlans.Clear();
            foreach (Entity area in m_Plans.Keys)
                if (!EntityManager.Exists(area) || EntityManager.HasComponent<Deleted>(area))
                    m_GonePlans.Add(area);
            if (m_GonePlans.Count == 0)
                return;
            foreach (Entity area in m_GonePlans)
                m_Plans.Remove(area);
            m_PlansRevision++;   // the map preview drops them too
        }

        /// <summary>The totals of the current plans (Offer) or of the converted areas (Review).</summary>
        internal void Totals(out int corridors, out int networks, out int bowls, out int lost, out int trails, out int refund, out int bandsKept,
            out int featuresDropped)
        {
            DropGonePlans();
            TrailConvertRules.Totals(m_Plans.Values, out corridors, out networks, out bowls, out lost, out trails, out refund, out bandsKept,
                out featuresDropped);
            if (m_Phase != Phase.Review || m_Plans.Count > 0)
                return;
            // Review after a load: the plans are not saved, the marks are. Count from SkiConverted and the trails that name their area.
            Dictionary<Entity, List<Entity>> bySource = TrailsBySource();
            using (NativeArray<Entity> conv = m_Converted.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < conv.Length; i++)
                {
                    switch (EntityManager.GetComponentData<SkiConverted>(conv[i]).Class)
                    {
                        case ConvertClass.Corridor: corridors++; break;
                        case ConvertClass.Network: networks++; break;
                        case ConvertClass.Bowl: bowls++; break;
                        case ConvertClass.Lost:
                            lost++;
                            if (EntityManager.TryGetComponent(conv[i], out SkiRunBinding b) && b.m_PaidAmount > 0)
                                refund += b.m_PaidAmount;
                            break;
                    }
                    if (bySource.TryGetValue(conv[i], out List<Entity> l))
                    {
                        trails += l.Count;
                        if ((EntityManager.GetComponentData<SkiTrail>(l[0]).m_Flags & TrailRules.FlagBandPinned) != 0)
                            bandsKept++;
                    }
                }
            }
        }

        /// <summary>The load pass looked for old runs: from then on TrailSystem.IsFrozenArea names the ones that wait. True once disabled.</summary>
        internal bool Looked => m_LoadPassDone || m_Disabled;

        internal int RunCount => m_Phase == Phase.Review ? ReviewRuns : m_Pending.Count;

        /// <summary>Up to <paramref name="max"/> rows that need the player's eye: lost runs, bowls, bands that the new shape reads otherwise.</summary>
        internal int Attention(List<AttentionRow> into, int max, out int more)
        {
            into.Clear();
            more = 0;
            foreach (KeyValuePair<Entity, ConvertPlan> kv in m_Plans)
            {
                ConvertPlan p = kv.Value;
                byte what = 0;
                if (p.Class == ConvertClass.Lost)
                    what = RowLost;
                else if (p.Class == ConvertClass.Bowl)
                    what = p.FeaturesDropped ? RowBowlFeatures : RowBowl;
                else if (m_Phase == Phase.Review && p.Trails.Count > 0 && p.Trails[0].Rating != 0 && m_ShapeBand.TryGetValue(kv.Key, out byte sb) &&
                         sb != 0 && sb != p.Trails[0].Rating)
                    what = RowBand;
                if (what == 0)
                    continue;
                if (into.Count >= max)
                {
                    more++;
                    continue;
                }
                into.Add(new AttentionRow
                {
                    Name = m_Names.TryGetValue(kv.Key, out string n) ? n : "",
                    What = what,
                    Refund = p.Refund,
                    Band = p.Trails.Count > 0 ? p.Trails[0].Rating : (byte)0,
                    ShapeBand = m_ShapeBand.TryGetValue(kv.Key, out byte s) ? s : (byte)0,
                });
            }
            return into.Count;
        }

        /// <summary>Every plan of the preview (the overlay draws them while the card is open).</summary>
        internal IEnumerable<KeyValuePair<Entity, ConvertPlan>> Plans => m_Plans;

        /// <summary>Moves on every change of Plans (a clear, a plan set, the loose-end joins): the preview overlay rebuilds its
        /// segment cache on a move and draws from the cache otherwise.</summary>
        internal int PlansRevision => m_PlansRevision;
        private int m_PlansRevision;

        internal bool ShowOverlay => CardOpen && (m_Phase == Phase.Offer || m_Phase == Phase.Saving);

        /// <summary>The plan of an old run that becomes trails (a corridor or a network with at least one trail). The piste map draws such a
        /// run as those trails (SkiPisteMapSystem.PlannedPieces); a bowl, a lost run or a run without a plan keeps its old outline.</summary>
        internal bool TryPlannedTrails(Entity area, out ConvertPlan plan) =>
            m_Plans.TryGetValue(area, out plan) && (plan.Class == ConvertClass.Corridor || plan.Class == ConvertClass.Network) && plan.Trails.Count > 0;

        /// <summary>The old outline of a planned run (the overlay draws bowls and lost runs by it).</summary>
        internal float2[] OldRingOf(Entity area) => m_Old.TryGetValue(area, out OldRun o) ? o.Ring : null;

        // ------------------------------------------------------------------------------------------------------------ helpers

        private void LogPlanTotals()
        {
            Totals(out int corridors, out int networks, out int bowls, out int lost, out int trails, out int refund, out int bands, out int dropped);
            Mod.Log.Info($"{Tag} [preview] {m_Plans.Count} old run(s): {corridors} corridor(s), {networks} network(s), {bowls} bowl(s), {lost} lost " +
                         $"(refund {refund} at Keep trails); {trails} trail(s); {bands} band(s) pinned; {dropped} bowl(s) without their guns or lights");
        }

        private int Today() => SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);

        private int FrozenDays() => m_FrozenDay < 0 ? 0 : Math.Max(0, Today() - m_FrozenDay);

        /// <summary>What the freeze puts at risk, in the log: the last closed month's resort income (every area's history).</summary>
        private void LogIncomeAtRisk()
        {
            long income = 0;
            int areas = 0;
            using (NativeArray<Entity> es = m_History.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    DynamicBuffer<SkiResortHistoryMonth> h = EntityManager.GetBuffer<SkiResortHistoryMonth>(es[i], isReadOnly: true);
                    if (h.Length == 0)
                        continue;
                    SkiResortHistoryMonth m = h[h.Length - 1];
                    income += (long)m.m_TicketIncome + m.m_LodgeIncome + m.m_PassIncome + m.m_LessonIncome;
                    areas++;
                }
            }
            Mod.Log.Info($"{Tag} [freeze] {m_Trails.FrozenCount} of {m_Pending.Count} old run(s) frozen until the player chooses: they score " +
                         $"nothing, make no snow and bill no upkeep; {m_Pending.Count - m_Trails.FrozenCount} cat track(s) stay in service (lodge supply). " +
                         $"Last closed month's resort income {income} over {areas} area(s) depends on runs.");
        }
    }
}
