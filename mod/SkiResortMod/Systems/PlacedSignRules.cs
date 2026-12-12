// Pure rules of the hand-placed trail signs (P14). The player places our existing sign props through the vanilla object tool, armed from the
// hub's Safety family (SkiResortHubUISystem.Signs.cs). The game saves them like any prop (Static, in the search tree: bulldoze and Move It
// work); a save names each by its prefab (StaticObjectPrefab + name), so the names below are save data now: never rename one.
//   * Kinds: the difficulty markers of the grading in use (North American: green circle, blue square, black diamond, double black; European:
//     the disc in five class colors) and the scheme-free hazard signs (caution cross, slow banner, merge diamond, rope line). One prefab per
//     kind, except the European disc: ONE prefab whose class color is a color variation (TrailSignRules.EuDiscColors). The hub picks the row
//     through the object tool's own color pick (ObjectToolSystem.colorVariationNumber = row + 1, ColorNumberOf). In Game mode vanilla
//     passes that pick to the placed object only in the Editor (ObjectToolBaseSystem.cs:1197-1200), so PlacedSignSystem stamps it on the
//     tool's preview as MeshColorVariation (StampColor); the placed object keeps it and vanilla saves it, so a load paints the same color.
//   * A hand-placed marker shows its symbol only: none of these prefabs carries a Write Everywhere layout (assets/we/junction/K45_WE/layouts
//     holds the blades, the lift board and the trailhead name strip only), so no trail name and no digits stand on it.
//   * Cost: vanilla's small placeable street objects cost 50 (EU_BusStop01 / EU_TaxiStop01 PlaceableObject m_ConstructionCost, the 1.7.0f1
//     prefab dump); a sign costs the same, the 12 m rope line twice that. PlacedSignSystem writes it into the prefab's PlaceableObjectData at
//     each load (prefab data, never saved).
// Pure: System only. Linked into tests/TrailBatch (PlacedSigns.cs, PS-1..PS-8).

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
            k.Scheme == PlacedSignScheme.Any || (k.Scheme == PlacedSignScheme.European) == (scheme == GradeScheme.European);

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
