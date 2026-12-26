// What a slide does to the trees in its snow, and which trees hold the snow of a start zone.
// No tree is removed: it turns into a stump or a dead tree, and the game grows a new one in the same place (Game.Simulation.TreeGrowthSystem).
// Pure file (Unity.Mathematics), linked into tests/ResortBatch (AV-T1..AV-T3). Engine notes: EngineNotes/SlideTreeRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public enum TreeFate : byte { Stands = 0, Stump = 1, Dead = 2 }

    public static class SlideTreeRules
    {
        public const byte FromSize = 3;
        // Game.Objects.TreeState
        public const byte Teen = 1, Adult = 2, Elderly = 4, DeadTree = 8, StumpTree = 16, Collected = 32;
        private const byte Grown = Teen | Adult | Elderly, Down = DeadTree | StumpTree;
        private const float DeadInside = 0.1f, DeadAtEdge = 0.55f;   // the share of the hit trees that stay upright, dead

        /// <summary>The share of the trees in its snow that a slide takes.</summary>
        public static float Share(byte size) => size < FromSize ? 0f : size == 3 ? 0.4f : size == 4 ? 0.8f : 0.95f;

        /// <summary>A living tree with a trunk: it holds snow, and a slide can break it. A child bends.</summary>
        public static bool Holds(byte state) => (state & Grown) != 0 && (state & Down) == 0;

        /// <summary>What a slide of <paramref name="size"/> does to a tree at <paramref name="p"/>. <paramref name="edge"/>: 0 on its line, 1 at the side
        /// of its snow, where more of the hit trees stay upright.</summary>
        public static TreeFate Of(byte size, float2 p, float edge, uint seed)
        {
            uint h = HazardSlideRules.Fmix32(math.hash((int2)math.round(p * 100f)) ^ seed);
            if ((h & 0xFFFF) / 65536f >= Share(size))
                return TreeFate.Stands;
            return (h >> 16) / 65536f < math.lerp(DeadInside, DeadAtEdge, math.saturate(edge)) ? TreeFate.Dead : TreeFate.Stump;
        }

        /// <summary>The state after the slide, as the game's own harvest writes it. Its growth starts at 0.</summary>
        public static byte After(byte state, TreeFate fate) =>
            fate == TreeFate.Stands ? state : (byte)((state & ~(Grown | Down | Collected)) | (fate == TreeFate.Dead ? DeadTree : StumpTree));
    }
}
