// TBarBareHill: the ground under a standing T-bar station as it was before the station cut its pad. The game keeps two height maps: the base
// map (what the terrain tools and our grading write) and the drawn one (the base map with every building and road cut in). A station that is
// being moved is measured on the base map where its old pad lies, so a place has one height wherever the station came from.
// One small read of the base map per station picked up (HeightmapWriter.Read, logged with its time), none while the preview moves.
// Main thread only. Null when the map cannot be read: the callers then use the straight line of StationAlign.BareGround.

using System;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    internal sealed class TBarBareHill
    {
        private readonly HeightmapWriter m_Map;
        private Entity m_Station;
        private Transform m_Stood;
        private GradeMap m_Frame;
        private int4 m_Rect;
        private ushort[] m_Texels;

        public TBarBareHill(World world) =>
            m_Map = new HeightmapWriter(world.GetOrCreateSystemManaged<TerrainSystem>(), world.GetOrCreateSystemManaged<WaterSystem>());

        /// <summary>No station is held any more: the next one reads the map again, because the terrain tools can change it in between.</summary>
        public void Forget() => m_Station = Entity.Null;

        /// <summary>The base map's height over the old pad of <paramref name="station"/>, which stands at <paramref name="stood"/>.</summary>
        public Func<float3, float> Under(StationDef def, Entity station, in Transform stood)
        {
            if (m_Station != station || !m_Stood.Equals(stood))
            {
                m_Station = station;
                m_Stood = stood;
                m_Texels = null;
                if (m_Map.TryMap(out m_Frame, out string _))
                {
                    float half = StationAlign.OldPadHalfM(def) * math.SQRT2;   // turned any way
                    int2 from = math.clamp((int2)math.floor(m_Frame.ToTexel(stood.m_Position.xz - half)), 0, m_Frame.Res - 2);
                    int2 to = math.clamp((int2)math.floor(m_Frame.ToTexel(stood.m_Position.xz + half)) + 1, from + 1, m_Frame.Res - 1);
                    m_Rect = new int4(from, to - from + 1);
                    m_Texels = m_Map.Read(m_Rect, "the hill under a T-bar station that is being moved");
                }
            }
            return m_Texels == null ? (Func<float3, float>)null : At;
        }

        /// <summary>Straight between the texel centers, as TerrainUtils.SampleHeight reads the drawn map.</summary>
        private float At(float3 p)
        {
            float2 t = math.clamp(m_Frame.ToTexel(p.xz) - m_Rect.xy, 0f, m_Rect.zw - 1);
            int2 c = math.min((int2)t, m_Rect.zw - 2);
            float2 f = t - c;
            float H(int i, int j) => m_Frame.ToHeight(m_Texels[(c.y + j) * m_Rect.z + c.x + i]);
            return math.lerp(math.lerp(H(0, 0), H(1, 0), f.x), math.lerp(H(0, 1), H(1, 1), f.x), f.y);
        }
    }
}
