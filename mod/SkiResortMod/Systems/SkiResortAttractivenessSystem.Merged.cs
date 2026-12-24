// SkiResortAttractivenessSystem, merged buildings (MergeRules header, SkiMergedLodge). A merged building is a top-level lodge of the
// tier its tag names (LodgeIdentity). It is linked to a sign like our own lodges. It counts only within SkiDayRules.SlopesideMaxM of a run or
// a lift station of that area, re-checked every recompute. It roots no supply chain, is never the job carrier and needs no road: its
// tier's jobs ride on the carrier like a mountain lodge's. Its AttractivenessProvider is never removed (vanilla cannot add a prefab's own
// back). The write combines its own vanilla value V with the share P (WriteProvidersJob, Merged).
// Engine notes: EngineNotes/SkiMergeSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem
    {
        /// <summary>A merged building linked to an area, waiting for the area's runs and lift stations (PlaceMerged).</summary>
        private struct MergedCandidate
        {
            public Entity Lodge;
            public LodgeDef Def;
            public bool Active;
            public bool HasRoad;
            public bool Destroyed;
            public float Own;   // its own efficiency (1 without factors)
        }

        /// <summary>One merged building as the last recompute saw it: the hub row and the card read this.</summary>
        internal struct MergedView
        {
            public Entity Building;
            public Entity Sign;          // Entity.Null = no area
            public int Tier;             // SkiCatalog.Lodges index
            public MergeRules.State State;
        }

        // This recompute's merged buildings: tier by entity (the walk), and the published views (swapped at the end of PlaceMerged).
        private readonly Dictionary<Entity, int> m_MergedTier = new Dictionary<Entity, int>();
        private Dictionary<Entity, MergedView> m_MergedViews = new Dictionary<Entity, MergedView>();
        private Dictionary<Entity, MergedView> m_MergedViewsNext = new Dictionary<Entity, MergedView>();
        private int m_MergedRevision;
        private bool m_SimTick;   // WriteProviders runs from OnUpdate, right after vanilla's write of this frame (not a paused recompute)

        /// <summary>++ when the published merged views change (the hub re-copies).</summary>
        internal int MergedRevision => m_MergedRevision;

        /// <summary>The merged buildings of the last recompute, any state. Clears <paramref name="into"/>.</summary>
        internal int CopyMergedViews(List<MergedView> into)
        {
            into.Clear();
            foreach (var pair in m_MergedViews)
                into.Add(pair.Value);
            return into.Count;
        }

        internal bool TryGetMergedView(Entity building, out MergedView view)
        {
            return m_MergedViews.TryGetValue(building, out view);
        }

        /// <summary>The area's share P this recompute writes into a merged building (its provider becomes round(sqrt(V^2 + P^2))).
        /// 0 for one that is not counted. False when the building is not merged or gets no write yet.</summary>
        internal bool TryGetMergedShare(Entity building, out int share)
        {
            share = 0;
            return m_MergedTier.ContainsKey(building) && m_Cur.WriteValues.TryGetValue(building, out share);
        }

        /// <summary>SkiMergeSystem after a merge, an unmerge or a tier change: recompute on the next tick (or now while paused).</summary>
        internal void RequestMergedRecompute()
        {
            RequestRecompute(ReasonMerged);
            if (m_Simulation != null && m_Simulation.selectedSpeed == 0f)
                RecomputeWhilePaused();
        }

        internal const string ReasonMerged = "merged building changed";

        /// <summary>The merge overlay armed while no slopeside geometry is published (armed while paused right after a load,
        /// "0 building(s) scanned" until the sim ran: the recompute that publishes it runs on the first GameSimulation tick). The watcher
        /// (ModificationEnd, runs paused) takes the ask and runs one recompute while paused (TakeOverlayAsk).</summary>
        internal const string ReasonOverlay = "merge overlay armed with no slopeside geometry yet";
        private bool m_OverlayAsk;

        /// <summary>SkiMergeOverlaySystem: publish the slopeside geometry now if the game is paused (see ReasonOverlay).</summary>
        internal void AskSlopesideForOverlay() => m_OverlayAsk = true;

        internal const string ReasonHub = "hub opened before the first links";
        private bool m_HubAsk;

        /// <summary>The hub opened. A city loaded paused has no links yet, so no lodge is the ski area's, there are no base names and no service
        /// on the trail map: the watcher derives them now instead of at the first simulation tick.</summary>
        internal void AskLinksForHub()
        {
            if (m_Recomputes == 0)
                m_HubAsk = true;
        }

        /// <summary>The watcher: true once per ask, while there are still no links.</summary>
        internal bool TakeHubAsk()
        {
            bool ask = m_HubAsk && m_Recomputes == 0;
            m_HubAsk = false;
            return ask;
        }

        /// <summary>The watcher: true once per ask (the flag is cleared).</summary>
        internal bool TakeOverlayAsk()
        {
            bool ask = m_OverlayAsk;
            m_OverlayAsk = false;
            return ask;
        }

        private void ResetMerged()
        {
            m_MergedTier.Clear();
            m_MergedViews.Clear();
            m_MergedViewsNext.Clear();
            m_MergedRevision++;
            m_SlopeStations.Clear();
            m_SlopeOutlines.Clear();
            m_SlopeRevision++;
        }

        /// <summary>The merged walk runs after the park walk. Every top-level tagged building that is not ours and still qualifies (Classify)
        /// joins m_LiveLodges and the top-level list as a lodge. The walk lists one that no longer qualifies (a changed or missing asset) as
        /// AssetMissing and counts it for nothing. The tag is never removed here.</summary>
        private void CollectMerged()
        {
            m_MergedTier.Clear();
            m_MergedViewsNext.Clear();
            if (m_MergedQuery.IsEmptyIgnoreFilter)
                return;
            HashSet<Entity> lodgePrefabs = m_PrefabCatalog.LodgePrefabSet;
            using (var entities = m_MergedQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity building = entities[i];
                    if (!EntityManager.TryGetComponent(building, out PrefabRef prefabRef) || lodgePrefabs.Contains(prefabRef.m_Prefab))
                        continue;   // our own lodge: its catalog row wins (LodgeIdentity), the park walk has it
                    SkiMergedLodge tag = EntityManager.GetComponentData<SkiMergedLodge>(building);
                    var view = new MergedView { Building = building, Sign = Entity.Null, Tier = tag.m_Tier, State = MergeRules.State.NoArea };
                    MergeRules.Facts facts = SkiMergeSystem.ReadFacts(EntityManager, m_PrefabCatalog, building, forTag: true);
                    bool kindOk = MergeRules.Classify(facts, out _) != MergeRules.Kind.None && tag.m_Tier < SkiCatalog.Lodges.Count;
                    if (!kindOk)
                    {
                        view.State = MergeRules.State.AssetMissing;
                        m_MergedViewsNext[building] = view;
                        continue;
                    }
                    m_MergedViewsNext[building] = view;
                    if (EntityManager.HasComponent<Owner>(building))
                        continue;
                    m_MergedTier[building] = tag.m_Tier;
                    m_LiveLodges.Add(building);
                    AddTopLevel(building, SchoolLinkRules.KindLodge);
                }
            }
        }

        /// <summary>A merged building of the last walk (SkiBaseAreaSystem: a hotel in a base).</summary>
        internal bool IsMergedLodge(Entity building) => m_MergedTier.ContainsKey(building);

        /// <summary>The tier row of a merged building of this walk (LodgeIdentity.Resolve with no catalog row). Null when not merged.</summary>
        private LodgeDef MergedDefOf(Entity building)
        {
            return m_MergedTier.TryGetValue(building, out int tier) ? LodgeIdentity.Resolve(null, true, tier, SkiCatalog.Lodges) : null;
        }

        /// <summary>This step runs after the runs and lifts of this recompute are known. A linked merged building within SlopesideMaxM of a run outline
        /// or a lift station of its own area joins that area. It joins as an active (or switched-off) lodge. Its tier weight goes on the
        /// carrier's staffing like a mountain lodge's. Then the views are published.</summary>
        private void PlaceMerged(Snapshot next)
        {
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot slot = next.Slots[s];
                for (int p = 0; p < slot.MergedPending.Count; p++)
                {
                    MergedCandidate c = slot.MergedPending[p];
                    MergeRules.State state;
                    if (c.Destroyed)
                        state = MergeRules.State.Destroyed;
                    else if (!Slopeside(c.Lodge, s, slot))
                        state = MergeRules.State.TooFar;
                    else if (!c.Active)
                    {
                        state = MergeRules.State.Inactive;
                        slot.Inactive.Add(c.Lodge);
                        slot.InactiveLodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = c.Def.Index });
                    }
                    else
                    {
                        state = MergeRules.State.Counted;
                        slot.Active.Add(c.Lodge);
                        slot.ActiveInfo.Add(new LodgeInfo
                        {
                            Lodge = c.Lodge,
                            LodgeIndex = (short)c.Def.Index,
                            SummitServed = false,
                            HasRoad = c.HasRoad,
                            Supplied = false,
                            Merged = true,
                        });
                        double weight = c.Def.B;
                        if (weight > 0.0)
                        {
                            slot.CarriedOwn.Add(c.Own);
                            slot.CarriedWeight.Add(weight);
                            slot.MountainInMean = true;
                        }
                    }
                    if (m_MergedViewsNext.TryGetValue(c.Lodge, out MergedView view))
                    {
                        view.Sign = slot.Sign;
                        view.State = state;
                        m_MergedViewsNext[c.Lodge] = view;
                    }
                }
            }
            // A merged building that is not counted carries no share: 0 at once, not at its next vanilla write. A ruin gets no vanilla write at all.
            foreach (Entity building in m_MergedTier.Keys)
            {
                if (m_MergedViewsNext.TryGetValue(building, out MergedView seen) && seen.State != MergeRules.State.Counted)
                    next.WriteValues[building] = 0;
            }
            if (!SameMergedViews(m_MergedViews, m_MergedViewsNext))
                m_MergedRevision++;
            Dictionary<Entity, MergedView> swap = m_MergedViews;
            m_MergedViews = m_MergedViewsNext;
            m_MergedViewsNext = swap;
            PublishSlopeside(next);
        }

        // The slopeside geometry of the last recompute, for the merge overlay (SkiMergeOverlaySystem). It holds every area's lift stations and run
        // outlines (the catalog's arrays, never written in place), and their xz bounds grown by SlopesideMaxM. The revision moves only
        // when a station or an outline changed, so the overlay rebuilds its list on a real change, not on every recompute.
        private readonly List<float2> m_SlopeStations = new List<float2>(16);
        private readonly List<float2[]> m_SlopeOutlines = new List<float2[]>(32);
        private readonly List<float2> m_SlopeStationsNext = new List<float2>(16);
        private readonly List<float2[]> m_SlopeOutlinesNext = new List<float2[]>(32);
        private float2 m_SlopeMin, m_SlopeMax;
        private int m_SlopeRevision;

        /// <summary>++ when the published slopeside geometry changes.</summary>
        internal int SlopesideRevision => m_SlopeRevision;

        private void PublishSlopeside(Snapshot next)
        {
            m_SlopeStationsNext.Clear();
            m_SlopeOutlinesNext.Clear();
            for (int s = 0; s < next.SlotCount; s++)
                m_SlopeStationsNext.AddRange(next.Slots[s].StationXz);
            for (int r = 0; r < m_RunOutlines.Count && r < m_RunAreas.Count; r++)
            {
                if (m_RunAreas[r] >= 0 && m_RunAreas[r] < next.SlotCount && m_RunOutlines[r] != null && m_RunOutlines[r].Length >= 2)
                    m_SlopeOutlinesNext.Add(m_RunOutlines[r]);
            }
            bool same = m_SlopeStationsNext.Count == m_SlopeStations.Count && m_SlopeOutlinesNext.Count == m_SlopeOutlines.Count;
            for (int i = 0; same && i < m_SlopeStations.Count; i++)
                same = math.all(m_SlopeStations[i] == m_SlopeStationsNext[i]);
            for (int i = 0; same && i < m_SlopeOutlines.Count; i++)
                same = ReferenceEquals(m_SlopeOutlines[i], m_SlopeOutlinesNext[i]);
            if (same)
                return;
            m_SlopeStations.Clear();
            m_SlopeStations.AddRange(m_SlopeStationsNext);
            m_SlopeOutlines.Clear();
            m_SlopeOutlines.AddRange(m_SlopeOutlinesNext);
            float2 min = new float2(float.PositiveInfinity), max = new float2(float.NegativeInfinity);
            for (int i = 0; i < m_SlopeStations.Count; i++)
            {
                min = math.min(min, m_SlopeStations[i]);
                max = math.max(max, m_SlopeStations[i]);
            }
            for (int i = 0; i < m_SlopeOutlines.Count; i++)
            {
                float2[] o = m_SlopeOutlines[i];
                for (int k = 0; k < o.Length; k++)
                {
                    min = math.min(min, o[k]);
                    max = math.max(max, o[k]);
                }
            }
            m_SlopeMin = min - SkiDayRules.SlopesideMaxM;
            m_SlopeMax = max + SkiDayRules.SlopesideMaxM;
            m_SlopeRevision++;
        }

        /// <summary>The geometry's bounds grown by SlopesideMaxM. False when no area has a station or a run.</summary>
        internal bool TryGetSlopesideBounds(out float2 min, out float2 max)
        {
            min = m_SlopeMin;
            max = m_SlopeMax;
            return m_SlopeStations.Count + m_SlopeOutlines.Count > 0;
        }

        /// <summary>Within SkiDayRules.SlopesideMaxM of any area's lift station or run outline (the rule of Slopeside, over every area: the
        /// merge overlay's "near a ski area").</summary>
        internal bool NearAnySlopeside(float2 xz)
        {
            float max = SkiDayRules.SlopesideMaxM;
            if (math.any(xz < m_SlopeMin) || math.any(xz > m_SlopeMax))
                return false;
            for (int i = 0; i < m_SlopeStations.Count; i++)
            {
                if (math.distancesq(xz, m_SlopeStations[i]) <= max * max)
                    return true;
            }
            for (int r = 0; r < m_SlopeOutlines.Count; r++)
            {
                if (LiftServedRule.OutlineWithin(xz, m_SlopeOutlines[r], max))
                    return true;
            }
            return false;
        }

        /// <summary>Within SkiDayRules.SlopesideMaxM of a lift station or a run outline of area <paramref name="slotIndex"/>.</summary>
        private bool Slopeside(Entity building, int slotIndex, AreaSlot slot)
        {
            if (!TryCachedXz(m_TopXz, building, out float2 xz))
                return false;
            float max = SkiDayRules.SlopesideMaxM;
            for (int i = 0; i < slot.StationXz.Count; i++)
            {
                if (math.distancesq(xz, slot.StationXz[i]) <= max * max)
                    return true;
            }
            for (int r = 0; r < m_RunOutlines.Count && r < m_RunAreas.Count; r++)
            {
                if (m_RunAreas[r] == slotIndex && LiftServedRule.OutlineWithin(xz, m_RunOutlines[r], max))
                    return true;
            }
            return false;
        }

        private static bool SameMergedViews(Dictionary<Entity, MergedView> a, Dictionary<Entity, MergedView> b)
        {
            if (a.Count != b.Count)
                return false;
            foreach (var pair in b)
            {
                if (!a.TryGetValue(pair.Key, out MergedView x))
                    return false;
                MergedView y = pair.Value;
                if (x.Sign != y.Sign || x.Tier != y.Tier || x.State != y.State)
                    return false;
            }
            return true;
        }

        /// <summary>One merged building's write for WriteProvidersJob: the share P, flagged OwnSlice on the tick of its own update slice
        /// (MergeRules.IsOwnSlice). UpdateFrame is a shared component: a chunk read with no sync. Adds the runtime V cache when missing
        /// (it is never saved): on a tick through the EndFrameBarrier buffer, so the job skips the building on this tick (V unknown
        /// anyway: nothing is written until its own slice). False without a provider (SkiMergeSystem adds one at merge).</summary>
        private bool TryMergedWrite(Entity building, int share, out ProviderWrite write)
        {
            write = default;
            if (!EntityManager.HasComponent<AttractivenessProvider>(building))
                return false;
            if (!EntityManager.HasComponent<SkiMergedVanillaAttraction>(building))
            {
                if (m_OnTick)
                    m_TickBuffer.AddComponent(building, new SkiMergedVanillaAttraction());
                else
                    EntityManager.AddComponentData(building, new SkiMergedVanillaAttraction());   // perf-sync-ok: the paused path (ModificationEnd), the first paused recompute after a load
            }
            // Only on the simulation tick: a paused recompute's write would read back our own last value as V and grow it.
            bool ownSlice = false;
            if (m_SimTick && EntityManager.HasComponent<UpdateFrame>(building))
            {
                uint slice = SimulationUtils.GetUpdateFrameWithInterval(m_Simulation.frameIndex, 16, 16);
                ownSlice = MergeRules.IsOwnSlice(slice, EntityManager.GetSharedComponent<UpdateFrame>(building).m_Index);
            }
            write = new ProviderWrite { Target = building, Value = share, Merged = true, OwnSlice = ownSlice, Ruin = EntityManager.HasComponent<Destroyed>(building) };
            return true;
        }
    }
}
