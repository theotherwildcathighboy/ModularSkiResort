// The seam between the avalanches of the whole map (SkiAvalancheMapSystem, SkiMapSlideSystem and their rule files) and the ski resort: all
// the map part asks of trails, lifts, the resort's weather table, its road debris, its slide look and the hub. SkiHazardSystem.MapSlide.cs
// implements it. The map part names no other type of the resort, so it can move into a mod of its own.

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The year's hourly weather and the snow line. The arrays are the host's own: read them, never keep them past the call.</summary>
    internal struct MapSlideClimate
    {
        public float[] Precip, Ambient;
        public int Hour, Year, Revision;
        public float BaseH, Lapse, Freezing;
    }

    /// <summary>One slide as the host sees it.</summary>
    internal struct MapSlideView
    {
        public Entity Key;             // the slide's key in memory (no real entity)
        public float2[] Walk;          // its line, and on past its end for the powder cloud
        public float2[] Sides;         // how wide its snow lies along that line (SlideWidthRules.Sides)
        public AvalancheZone Zone;     // the slide and the rows of that snow, as the avalanche map tests them
        public List<SlideRow> Rows;
        public float2 Release;
        public float LengthM, HalfM;   // the slide's part of the line, and the most its snow reaches to a side
        public byte Size;
        public uint StartFrame;
        public float Pace;             // the seconds of its look (IMapSlideHost.Pace)
        public int UntilFrame;         // its debris is gone
    }

    internal interface IMapSlideHost
    {
        /// <summary>False until the year is sampled.</summary>
        bool TryClimate(out MapSlideClimate climate);

        /// <summary>The city's Natural disasters setting.</summary>
        bool DisastersOn { get; }

        /// <summary>The ground of the ski areas: trails and lift lines, and in <paramref name="buildings"/> the building prefabs that
        /// belong to one and the single buildings that are merged into one.</summary>
        void OwnGround(List<OwnStretch> stretches, List<Entity> buildings);

        /// <summary>The game's structural integrity of a building prefab.</summary>
        float Integrity(Entity prefab);

        string NameOf(Entity building, Entity prefab);

        /// <summary>It must not go away now: a skier is held there, or it belongs to a ski area (a merge during the slide).</summary>
        bool Busy(Entity building);

        /// <summary>The game's own collapse: damage, ruin, icon. False when the game lacks a part of it.</summary>
        bool Destroy(Entity building, Entity prefab, Entity key);

        /// <summary>The look's pace for a slide that starts now (the cloud's).</summary>
        float Pace { get; }

        /// <summary>Draws the slide's bed, crown and pile, and with <paramref name="cloud"/> its powder cloud.</summary>
        void Show(in MapSlideView slide, bool cloud);

        void Hide(Entity key);

        /// <summary>Slows the roads and tracks among <paramref name="edges"/> and lets them be cleared, as after a slide on a trail.</summary>
        void LayDebris(in MapSlideView slide, double hours, List<Entity> edges);

        /// <summary>The slide is down: the city's records, and the player hears of it when it hit buildings. <paramref name="building"/> is the first one it
        /// destroyed, else the first one it damaged, else Null.</summary>
        void Tell(in MapSlideView slide, Entity building, int destroyed, int damaged);
    }

    internal static class MapSlideHost
    {
        internal static IMapSlideHost Current;
    }
}
