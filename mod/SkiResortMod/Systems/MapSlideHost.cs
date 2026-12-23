// The seam between the avalanches of the whole map (SkiAvalancheMapSystem, SkiMapSlideSystem and their rule files) and the ski resort: all
// the map part asks of trails, lifts, the resort's weather table, its road debris, its slide look and the hub. SkiHazardSystem.MapSlide.cs
// implements it. The map part names no other type of the resort, so it can move into a mod of its own (docs/research/1.2/R299.md).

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
        public float2 Release;
        public float LengthM, HalfM;   // the slide's part of the line, and its deposit's half width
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

        /// <summary>The ground of the ski areas: trails and lift lines, and the building prefabs that belong to one.</summary>
        void OwnGround(List<OwnStretch> stretches, List<Entity> buildingPrefabs);

        /// <summary>The game's structural integrity of a building prefab.</summary>
        float Integrity(Entity prefab);

        string NameOf(Entity building, Entity prefab);

        /// <summary>A skier is held at this building (a hotel's guest on the way): it must not go away now.</summary>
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
    }

    internal static class MapSlideHost
    {
        internal static IMapSlideHost Current;
    }
}
