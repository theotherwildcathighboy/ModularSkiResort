// Pure rules of the hand-placed trail signs: the kinds, their prefab names, costs and the European disc's color pick.
// The player places them through the vanilla object tool, armed from the hub's Safety family (SkiResortHubUISystem.Signs.cs).
// A save names each placed sign by its prefab (StaticObjectPrefab + name), so the names below are save data: never rename one.
// The European disc is ONE prefab whose class color is a color variation; PlacedSignSystem stamps the pick (StampColor).
// Pure: System only. Linked into tests/TrailBatch (PlacedSigns.cs, PS-1..PS-9).
// Engine notes: EngineNotes/PlacedSignRules.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>Which grading scheme shows a kind in the hub.</summary>
    public enum PlacedSignScheme : byte
    {
        Any = 0,
        NorthAmerican = 1,
        European = 2,
    }

    /// <summary>One placeable sign kind.</summary>
    public readonly struct PlacedSignKind
    {
        /// <summary>The hub's id (bindings.ts SignToolState.kinds, the placeSign trigger). Stable: the UI keys its icons on it.</summary>
        public readonly string Id;
        /// <summary>The StaticObjectPrefab the object tool places.</summary>
        public readonly string Prefab;
        /// <summary>The prefab's color variation row (-1 = one look).</summary>
        public readonly int Variation;
        /// <summary>The prefab's color variation count (0 = one look).</summary>
        public readonly int Variations;
        public readonly PlacedSignScheme Scheme;
        /// <summary>A difficulty marker (else a hazard sign).</summary>
        public readonly bool Difficulty;
        /// <summary>PlaceableObjectData.m_ConstructionCost.</summary>
        public readonly uint Cost;

        public PlacedSignKind(string id, string prefab, int variation, int variations, PlacedSignScheme scheme, bool difficulty, uint cost)
        {
            Id = id;
            Prefab = prefab;
            Variation = variation;
            Variations = variations;
            Scheme = scheme;
            Difficulty = difficulty;
            Cost = cost;
        }
    }

    public static class PlacedSignRules
    {
        /// <summary>A sign's cost (vanilla's bus or taxi stop sign: 50).</summary>
        public const uint SignCost = 50;
        /// <summary>The 12 m rope line: two posts and a rope.</summary>
        public const uint RopeCost = 100;
        private static readonly int DiscRows = TrailSignRules.EuDiscColors.Length;

        /// <summary>Every kind, in the hub's order: the North American markers, the European discs, then the hazard signs.</summary>
        public static readonly PlacedSignKind[] Kinds =
        {
            new PlacedSignKind("naGreen", TrailSignRules.MarkerCircle, -1, 0, PlacedSignScheme.NorthAmerican, true, SignCost),
            new PlacedSignKind("naBlue", TrailSignRules.MarkerSquare, -1, 0, PlacedSignScheme.NorthAmerican, true, SignCost),
            new PlacedSignKind("naBlack", TrailSignRules.MarkerDiamond, -1, 0, PlacedSignScheme.NorthAmerican, true, SignCost),
            new PlacedSignKind("naDouble", TrailSignRules.MarkerDouble, -1, 0, PlacedSignScheme.NorthAmerican, true, SignCost),
            new PlacedSignKind("euGreen", TrailSignRules.MarkerDisc, DiscRow(SignStyle.EuGreen), DiscRows, PlacedSignScheme.European, true, SignCost),
            new PlacedSignKind("euBlue", TrailSignRules.MarkerDisc, DiscRow(SignStyle.EuBlue), DiscRows, PlacedSignScheme.European, true, SignCost),
            new PlacedSignKind("euRed", TrailSignRules.MarkerDisc, DiscRow(SignStyle.EuRed), DiscRows, PlacedSignScheme.European, true, SignCost),
            new PlacedSignKind("euBlack", TrailSignRules.MarkerDisc, DiscRow(SignStyle.EuBlack), DiscRows, PlacedSignScheme.European, true, SignCost),
            new PlacedSignKind("euRoute", TrailSignRules.MarkerDisc, DiscRow(SignStyle.EuRoute), DiscRows, PlacedSignScheme.European, true, SignCost),
            new PlacedSignKind("caution", TrailSignRules.CautionPrefab, -1, 0, PlacedSignScheme.Any, false, SignCost),
            new PlacedSignKind("slow", TrailSignRules.SlowPrefab, -1, 0, PlacedSignScheme.Any, false, SignCost),
            new PlacedSignKind("merge", TrailSignRules.MergePrefab, -1, 0, PlacedSignScheme.Any, false, SignCost),
            new PlacedSignKind("rope", TrailSignRules.Rope12, -1, 0, PlacedSignScheme.Any, false, RopeCost),
        };

        private static int DiscRow(SignStyle style) => Array.IndexOf(TrailSignRules.EuDiscColors, style);

        /// <summary>The distinct prefab names of the kinds, in Kinds order (the system resolves them once per load).</summary>
        public static readonly string[] Prefabs = BuildPrefabs();

        private static string[] BuildPrefabs()
        {
            var names = new List<string>();
            foreach (PlacedSignKind k in Kinds)
                if (!names.Contains(k.Prefab))
                    names.Add(k.Prefab);
            return names.ToArray();
        }

        /// <summary>The index of a kind id in Kinds, -1 for an unknown id (an older or newer bundle).</summary>
        public static int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id))
                return -1;
            for (int i = 0; i < Kinds.Length; i++)
                if (string.Equals(Kinds[i].Id, id, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>Does the hub offer this kind under the grading scheme in use? A marker of the other scheme would read wrong next to the
        /// trail's own signs; the hazard signs read the same in both.</summary>
        public static bool Offered(PlacedSignKind k, GradeScheme scheme) =>
            !Retired(k) && (k.Scheme == PlacedSignScheme.Any || (k.Scheme == PlacedSignScheme.European) == (scheme == GradeScheme.European));

        /// <summary>Not offered any more: the 12 m rope, since the rope line is drawn (SkiCatalog.Names.RopeLine). The kind and its prefab
        /// stay, for the ropes that stand in saves.</summary>
        public static bool Retired(PlacedSignKind k) => string.Equals(k.Prefab, TrailSignRules.Rope12, StringComparison.Ordinal);

        /// <summary>The kinds the hub offers (Kinds order): offered under the scheme and with the prefab loaded.</summary>
        public static List<int> OfferedKinds(GradeScheme scheme, Func<string, bool> loaded)
        {
            var out_ = new List<int>(Kinds.Length);
            for (int i = 0; i < Kinds.Length; i++)
                if (Offered(Kinds[i], scheme) && (loaded == null || loaded(Kinds[i].Prefab)))
                    out_.Add(i);
            return out_;
        }

        /// <summary>The object tool's color pick for a kind (ObjectToolSystem.colorVariationNumber): the variation whose ColorProperties row is
        /// number - 1 (MeshColorSystem.TryGetSelectedColor matches ColorVariation.m_SourceIndex, ColorProperties.cs:202 sets it to the row);
        /// 0 = the game's own pick (a one-look kind).</summary>
        public static int ColorNumberOf(PlacedSignKind k) => k.Variation < 0 || k.Variations <= 1 ? 0 : k.Variation + 1;

        /// <summary>The color number to stamp on an object tool preview as MeshColorVariation, 0 = no write: only a new object (the tool's
        /// Create preview, no original: a moved object keeps its own) of a prefab with color variations, while the tool's pick is set
        /// (<paramref name="toolColor"/> > 0) and the preview lacks it (<paramref name="existing"/>: its MeshColorVariation number, 0 = none).</summary>
        public static int StampColor(bool hasVariations, bool create, bool hasOriginal, int toolColor, int existing)
        {
            if (!hasVariations || !create || hasOriginal || toolColor <= 0 || toolColor > 255)
                return 0;
            return existing == toolColor ? 0 : toolColor;
        }

        /// <summary>The kind the object tool places now: the kind of its prefab and color pick, else the first kind of that prefab (a disc
        /// with the game's own pick, 0). -1 when the prefab is none of ours.</summary>
        public static int ActiveKind(string toolPrefab, int colorNumber)
        {
            if (string.IsNullOrEmpty(toolPrefab))
                return -1;
            int first = -1;
            for (int i = 0; i < Kinds.Length; i++)
            {
                if (!string.Equals(Kinds[i].Prefab, toolPrefab, StringComparison.Ordinal))
                    continue;
                if (ColorNumberOf(Kinds[i]) == colorNumber)
                    return i;
                if (first < 0)
                    first = i;
            }
            return first;
        }
    }
}
