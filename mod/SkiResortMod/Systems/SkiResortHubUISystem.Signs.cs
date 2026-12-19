// SkiResortHubUISystem, hand-placed trail signs (PlacedSignRules header). The Safety family's Signs tile docks the sign kinds; picking
// one arms the VANILLA object tool with that sign prefab (ToolSystem.ActivatePrefabTool), so vanilla placement rules, costs, bulldoze,
// Move It and the save all apply. The European disc's class color is the object tool's own color pick (colorVariationNumber), set right
// after the prefab because its setter resets it (ObjectToolSystem.cs:2505-2520, decompile 1.7.0f1). Vanilla hands the pick to the
// placed object only in the Editor, so PlacedSignSystem stamps it on the preview.
// Binding `signTool` (bindings.ts SignToolState): {active, kinds, costs}: the kinds offered now (PlacedSignSystem), each kind's
// PlaceableObjectData cost, and the armed kind ("" = none). A panel binding: computed only while observed (ValueBinding dedups).
// Trigger `placeSign(id)`: arms that kind; the active kind again or "" stops (the default tool), like a launch tile.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>Bindings.ts SignToolState.</summary>
        public struct HubSignTool : IJsonWritable, IEquatable<HubSignTool>
        {
            public string Active;
            public string[] Kinds;
            public int[] Costs;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.SignToolState");
                writer.PropertyName("active");
                writer.Write(Active ?? "");
                writer.PropertyName("kinds");
                int n = Kinds?.Length ?? 0;
                writer.ArrayBegin((uint)n);
                for (int i = 0; i < n; i++)
                    writer.Write(Kinds[i] ?? "");
                writer.ArrayEnd();
                writer.PropertyName("costs");
                int c = Costs?.Length ?? 0;
                writer.ArrayBegin((uint)c);
                for (int i = 0; i < c; i++)
                    writer.Write(Costs[i]);
                writer.ArrayEnd();
                writer.TypeEnd();
            }

            public bool Equals(HubSignTool other)
            {
                if (!string.Equals(Active ?? "", other.Active ?? "", StringComparison.Ordinal))
                    return false;
                int n = Kinds?.Length ?? 0, c = Costs?.Length ?? 0;
                if (n != (other.Kinds?.Length ?? 0) || c != (other.Costs?.Length ?? 0))
                    return false;
                for (int i = 0; i < n; i++)
                    if (!string.Equals(Kinds[i], other.Kinds[i], StringComparison.Ordinal))
                        return false;
                for (int i = 0; i < c; i++)
                    if (Costs[i] != other.Costs[i])
                        return false;
                return true;
            }

            public override bool Equals(object obj) => obj is HubSignTool o && Equals(o);
            public override int GetHashCode() => (Active ?? "").GetHashCode() * 31 + (Kinds?.Length ?? 0);
        }

        private ValueBinding<HubSignTool> m_SignToolBinding;

        /// <summary>Counter for the DUMP and the bridge: sign kinds armed this load.</summary>
        public int SignsArmed;

        private void OnPlaceSign(string id) =>
            Trigger("placeSign", new Request { Kind = RequestKind.PlaceSign, Text = id ?? "" });

        private void ResetSignTool()
        {
            SignsArmed = 0;
            m_SignToolBinding?.Update(default);
        }

        /// <summary>The kind the object tool places now (PlacedSignRules.Kinds index), -1 when it places none of ours.</summary>
        internal int ActiveSignKind()
        {
            PlacedSignSystem signs = PlacedSignSystem.Current;
            if (signs == null || m_ToolSystem.activeTool != m_ObjectTool || m_ObjectTool.prefab == null ||
                m_ObjectTool.actualMode != ObjectToolSystem.Mode.Create)
                return -1;
            // r238: prefab.name makes a new string on every call; the answer is cached per prefab object and color variation
            PrefabBase prefab = m_ObjectTool.prefab;
            int variation = m_ObjectTool.colorVariationNumber;
            if (ReferenceEquals(prefab, m_SignKindPrefab) && variation == m_SignKindVariation && signs.LoadGeneration == m_SignKindGeneration)
                return m_SignKindCached;
            string name = prefab.name;
            int kind = signs.Loaded(name) ? PlacedSignRules.ActiveKind(name, variation) : -1;
            m_SignKindPrefab = prefab;
            m_SignKindVariation = variation;
            m_SignKindGeneration = signs.LoadGeneration;
            m_SignKindCached = kind;
            return kind;
        }

        private PrefabBase m_SignKindPrefab;
        private int m_SignKindVariation, m_SignKindGeneration = -1, m_SignKindCached = -1;

        // The dock's kind and cost arrays, rebuilt only when the scheme or the load changed (r238: they were new arrays every frame the
        // hub was open).
        private string[] m_SignDockKinds = Array.Empty<string>();
        private int[] m_SignDockCosts = Array.Empty<int>();
        private GradeScheme m_SignDockScheme;
        private PlacedSignSystem m_SignDockOwner;
        private int m_SignDockGeneration = -1;

        /// <summary>The kinds offered now (PlacedSignRules.OfferedKinds under the scheme in use, prefab placeable this load).</summary>
        private List<int> OfferedSignKinds()
        {
            PlacedSignSystem signs = PlacedSignSystem.Current;
            if (signs == null)
                return new List<int>();
            return PlacedSignRules.OfferedKinds(DisplayState.Scheme, signs.Loaded);
        }

        /// <summary>A kind's cost as the object tool charges it: the prefab's PlaceableObjectData (PlacedSignSystem wrote ours; a later prefab
        /// with its own PlaceableObject keeps its number).</summary>
        private int SignCost(int kind)
        {
            Entity prefab = PlacedSignSystem.Current?.PrefabOf(PlacedSignRules.Kinds[kind].Prefab) ?? Entity.Null;
            return prefab != Entity.Null && EntityManager.TryGetComponent(prefab, out PlaceableObjectData p)
                ? (int)p.m_ConstructionCost
                : (int)PlacedSignRules.Kinds[kind].Cost;
        }

        /// <summary>PushPanelData: the sign dock's state, while observed.</summary>
        private void PushSignTool()
        {
            if (m_SignToolBinding == null || !m_SignToolBinding.active)
                return;
            PlacedSignSystem signs = PlacedSignSystem.Current;
            int generation = signs != null ? signs.LoadGeneration : -1;
            if (!ReferenceEquals(signs, m_SignDockOwner) || generation != m_SignDockGeneration || DisplayState.Scheme != m_SignDockScheme)
            {
                m_SignDockOwner = signs;
                m_SignDockGeneration = generation;
                m_SignDockScheme = DisplayState.Scheme;
                List<int> offered = OfferedSignKinds();
                m_SignDockKinds = new string[offered.Count];
                m_SignDockCosts = new int[offered.Count];
                for (int i = 0; i < offered.Count; i++)
                {
                    m_SignDockKinds[i] = PlacedSignRules.Kinds[offered[i]].Id;
                    m_SignDockCosts[i] = SignCost(offered[i]);
                }
            }
            string[] kinds = m_SignDockKinds;
            int[] costs = m_SignDockCosts;
            int active = ActiveSignKind();
            m_SignToolBinding.Update(new HubSignTool
            {
                Active = active >= 0 ? PlacedSignRules.Kinds[active].Id : "",
                Kinds = kinds,
                Costs = costs,
            });
        }

        /// <summary>placeSign: arm the object tool with a kind, or stop (the active kind again, or ""). One line each.</summary>
        private void ApplyPlaceSign(string id, string source)
        {
            int active = ActiveSignKind();
            int kind = PlacedSignRules.IndexOf(id);
            if (string.IsNullOrEmpty(id) || kind == active)
            {
                if (active < 0)
                {
                    LastTriggerText = $"placeSign \"{id}\": no sign tool active";
                    return;
                }
                m_ToolSystem.activeTool = m_DefaultTool;   // ToolSystem.cs:84-98
                Mod.Log.Info($"Hub [sign] {PlacedSignRules.Kinds[active].Id} stopped -> default tool ({source})");
                LastTriggerText = $"placeSign: {PlacedSignRules.Kinds[active].Id} stopped";
                return;
            }
            if (kind < 0)
            {
                Mod.Log.Info($"Hub [sign] refused: unknown kind \"{id}\" (an older or newer bundle?) ({source})");
                LastTriggerText = $"placeSign \"{id}\": unknown kind";
                return;
            }
            PlacedSignKind k = PlacedSignRules.Kinds[kind];
            if (!OfferedSignKinds().Contains(kind))
            {
                Mod.Log.Info($"Hub [sign] refused: {k.Id} is not offered now (grading scheme {DisplayState.Scheme}, or prefab '{k.Prefab}' " +
                             $"not loaded) ({source})");
                LastTriggerText = $"placeSign {k.Id}: not offered";
                return;
            }
            Entity prefabEntity = PlacedSignSystem.Current.PrefabOf(k.Prefab);
            if (!m_PrefabSystem.TryGetPrefab(prefabEntity, out ObjectPrefab prefab))
            {
                Mod.Log.Warn($"Hub [sign] refused: prefab '{k.Prefab}' has no ObjectPrefab this load ({source})");
                LastTriggerText = $"placeSign {k.Id}: prefab missing";
                return;
            }
            bool ok = m_ToolSystem.ActivatePrefabTool(prefab);   // ToolSystem.cs:263-277: the object tool takes any ObjectPrefab
            bool onObjectTool = ok && m_ToolSystem.activeTool == m_ObjectTool;
            int color = PlacedSignRules.ColorNumberOf(k);
            if (onObjectTool)
                m_ObjectTool.colorVariationNumber = color;   // after the prefab: its setter resets the pick (ObjectToolSystem.cs:2505-2520)
            if (onObjectTool)
                SignsArmed++;
            string line = $"Hub [sign] {k.Id} -> {ToolId(m_ToolSystem.activeTool)} prefab {k.Prefab} color {color} ok={onObjectTool} ({source})";
            if (onObjectTool)
                Mod.Log.Info(line);
            else
                Mod.Log.Warn(line + " — the object tool did not take the prefab");
            LastTriggerText = $"placeSign {k.Id}: {(onObjectTool ? "ok" : "refused")}";
        }
    }
}
