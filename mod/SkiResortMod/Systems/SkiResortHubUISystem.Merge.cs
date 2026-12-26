// SkiResortHubUISystem, city buildings used as lodges (MergeRules header; the code says merge). The card is SkiResortHubUISystem.Card.cs; its
// buttons are the triggers makeLodge (entity) and stopLodge (entity), and SkiMergeSystem does the work. The tile "Use as lodge" fires
// armMergeOverlay (bool). `mergeOverlay` says whether SkiMergeOverlaySystem is armed and how many buildings it outlines (green: can be a lodge,
// blue: a hotel of a ski area, gray: lot too small), and whether any ski area has a trail or a lift station yet (Geometry), with the reach in
// meters (ReachM = SlopesideMaxM). `buildings` carries the rows of the used buildings (RefreshMergedRows).
// Engine notes: EngineNotes/SkiMergeSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>bindings.ts MergeOverlayState. With no run outline and no lift station (Geometry false) the overlay has no
        /// building to offer, and the hub says so.</summary>
        public struct HubMergeOverlay : IJsonWritable, IEquatable<HubMergeOverlay>
        {
            public bool Armed;
            public int Allowed;
            public int TooSmall;
            public int Hotels;
            public bool Geometry;
            public int ReachM;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.MergeOverlayState");
                writer.PropertyName("armed");
                writer.Write(Armed);
                writer.PropertyName("allowed");
                writer.Write(Allowed);
                writer.PropertyName("tooSmall");
                writer.Write(TooSmall);
                writer.PropertyName("hotels");
                writer.Write(Hotels);
                writer.PropertyName("geometry");
                writer.Write(Geometry);
                writer.PropertyName("reachM");
                writer.Write(ReachM);
                writer.TypeEnd();
            }

            public bool Equals(HubMergeOverlay other) =>
                Armed == other.Armed && Allowed == other.Allowed && TooSmall == other.TooSmall && Hotels == other.Hotels && Geometry == other.Geometry && ReachM == other.ReachM;

            public override bool Equals(object obj) => obj is HubMergeOverlay other && Equals(other);

            public override int GetHashCode() => (Armed ? 1 : 0) ^ (Allowed * 397) ^ (TooSmall * 7919) ^ (Hotels * 31) ^ (Geometry ? 104729 : 0);
        }

        private ValueBinding<HubMergeOverlay> m_MergeOverlayBinding;   // panel binding, no Demand
        private SkiMergeOverlaySystem m_MergeOverlay;
        private SkiMergeSystem m_Merge;
        private int m_MergedRowsRevision = int.MinValue, m_MergedPushRevision, m_MergedRowsFrames;
        private readonly List<SkiResortAttractivenessSystem.MergedView> m_MergedViewScratch = new List<SkiResortAttractivenessSystem.MergedView>(4);
        private readonly List<MergedRow> m_MergedRows = new List<MergedRow>(4);

        private struct MergedRow
        {
            public Entity Sign;
            public Entity Building;
            public string Name;
            public int Tier;
            public int State;
            public int Monthly;
        }

        private void ResetMerged()
        {
            m_MergedRows.Clear();
            m_MergedRowsRevision = int.MinValue;
            m_MergedPushRevision++;
        }

        private void OnUseAsLodge(Entity building) => Trigger("makeLodge", new Request { Kind = RequestKind.UseAsLodge, Entity = building });

        private void OnStopLodge(Entity building) => Trigger("stopLodge", new Request { Kind = RequestKind.StopLodge, Entity = building });

        private void OnArmMergeOverlay(bool on) =>
            Trigger("armMergeOverlay", new Request { Kind = RequestKind.ArmMergeOverlay, Bool = on });

        private SkiMergeOverlaySystem MergeOverlay => m_MergeOverlay ?? (m_MergeOverlay = World.GetOrCreateSystemManaged<SkiMergeOverlaySystem>());

        private void ApplyArmMergeOverlay(bool on, string source)
        {
            MergeOverlay.RequestArmed(on);
            LastTriggerText = $"armMergeOverlay {on}{SourceSuffix(source)}";
        }

        /// <summary>`mergeOverlay`: a struct compare per frame while the panel observes it.</summary>
        private void PushMergeOverlay()
        {
            if (!m_MergeOverlayBinding.active)
                return;
            SkiMergeOverlaySystem o = MergeOverlay;
            m_MergeOverlayBinding.Update(new HubMergeOverlay
            {
                Armed = o.Armed,
                Allowed = o.Armed ? o.AllowedCount : 0,
                TooSmall = o.Armed ? o.TooSmallCount : 0,
                Hotels = o.Armed ? o.HotelCount : 0,
                Geometry = m_Attractiveness.TryGetSlopesideBounds(out _, out _),
                ReachM = (int)SkiDayRules.SlopesideMaxM,
            });
        }

        private SkiMergeSystem MergeSystem => m_Merge ?? (m_Merge = World.GetOrCreateSystemManaged<SkiMergeSystem>());

        private void ApplyUseAsLodge(Entity building, string source)
        {
            SkiMergeSystem.Outcome outcome = MergeSystem.Merge(building);
            LastTriggerText = $"makeLodge {SkiLog.Ent(building)}: {outcome}{SourceSuffix(source)}";
            m_CardTicks = 0;   // refresh the card on the next frame
        }

        private void ApplyStopLodge(Entity building, string source)
        {
            SkiMergeSystem.Outcome outcome = MergeSystem.Unmerge(building);
            LastTriggerText = $"stopLodge {SkiLog.Ent(building)}: {outcome}{SourceSuffix(source)}";
            m_CardTicks = 0;
        }

        /// <summary>The name of a city building for the Buildings view: the player's own name as typed, else the game's localized
        /// name, else the localized "Assets.NAME[prefab]" of its prefab (a building from another mod whose Localization points nowhere),
        /// else the asset id as words (HubRules.ReadableBuildingName).</summary>
        private string CityBuildingName(Entity building)
        {
            if (m_NameSystem.TryGetCustomName(building, out string custom) && !string.IsNullOrEmpty(custom))
                return custom;
            string name = m_NameSystem.GetRenderedLabelName(building);
            if (!string.IsNullOrEmpty(name) && name.IndexOf(' ') >= 0)
                return name;
            try
            {
                if (EntityManager.TryGetComponent(building, out Game.Prefabs.PrefabRef pref) && pref.m_Prefab != Entity.Null)
                {
                    string prefabName = m_PrefabSystem.GetPrefabName(pref.m_Prefab);
                    var dictionary = Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary;
                    if (!string.IsNullOrEmpty(prefabName) && dictionary != null &&
                        dictionary.TryGetValue("Assets.NAME[" + prefabName + "]", out string localized) && !string.IsNullOrEmpty(localized))
                        return localized;
                }
            }
            catch (Exception)
            {
                // a prefab being torn down: the id as words below
            }
            return HubRules.ReadableBuildingName(name);
        }

        /// <summary>The merged rows of `buildings`, rebuilt when the merged views moved, else every SkiDayRefreshFrames for names and fees.</summary>
        private void RefreshMergedRows()
        {
            int revision = m_Attractiveness.MergedRevision;
            if (revision == m_MergedRowsRevision && ++m_MergedRowsFrames < SkiDayRefreshFrames)
                return;
            m_MergedRowsRevision = revision;
            m_MergedRowsFrames = 0;
            RebuildMergedRows();
        }

        private void RebuildMergedRows()
        {
            m_Attractiveness.CopyMergedViews(m_MergedViewScratch);
            bool changed = m_MergedViewScratch.Count != m_MergedRows.Count;
            var rows = new List<MergedRow>(m_MergedViewScratch.Count);
            for (int i = 0; i < m_MergedViewScratch.Count; i++)
            {
                SkiResortAttractivenessSystem.MergedView v = m_MergedViewScratch[i];
                if (!EntityManager.Exists(v.Building))
                    continue;
                rows.Add(new MergedRow
                {
                    Sign = v.Sign,
                    Building = v.Building,
                    Name = CityBuildingName(v.Building),
                    Tier = v.Tier,
                    State = (int)v.State,
                    Monthly = MergeRules.Billed(v.State) ? MergeSystem.MonthlyFeeOf(v.Building, v.Tier) : 0,
                });
            }
            rows.Sort((a, c) => string.CompareOrdinal(a.Name ?? "", c.Name ?? ""));
            for (int i = 0; !changed && i < rows.Count; i++)
            {
                MergedRow a = rows[i], c = m_MergedRows[i];
                changed = a.Building != c.Building || a.Sign != c.Sign || a.Tier != c.Tier || a.State != c.State || a.Monthly != c.Monthly ||
                          !string.Equals(a.Name, c.Name, StringComparison.Ordinal);
            }
            if (!changed)
                return;
            m_MergedRows.Clear();
            m_MergedRows.AddRange(rows);
            m_MergedPushRevision++;
        }
    }
}
