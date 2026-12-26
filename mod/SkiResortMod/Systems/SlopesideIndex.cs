// The slopeside geometry of every ski area: lift stations and trail outlines with the area they belong to, and the Welcome Signs.
// One rule for the merge card, the merge itself, the overlay and the count: a building counts when it stands within the reach of a
// station or an outline of the area it joins (the nearest sign within the tether). Another area's trails next door do not help it.
// Pure file: System.Collections.Generic and Unity.Mathematics only (tests/BuildingBatch links it).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class SlopesideIndex
    {
        private readonly SkiResortIndex m_Signs = new SkiResortIndex();
        private readonly List<float2> m_Stations = new List<float2>(16);
        private readonly List<EntityRef> m_StationAreas = new List<EntityRef>(16);
        private readonly List<float2[]> m_Outlines = new List<float2[]>(32);
        private readonly List<EntityRef> m_OutlineAreas = new List<EntityRef>(32);

        /// <summary>Some area has a lift station or a trail outline.</summary>
        public bool HasGeometry => m_Stations.Count + m_Outlines.Count > 0;

        public void Clear()
        {
            m_Signs.Clear();
            m_Stations.Clear();
            m_StationAreas.Clear();
            m_Outlines.Clear();
            m_OutlineAreas.Clear();
        }

        public void AddSign(EntityRef sign, float2 xz) => m_Signs.Add(sign, xz);

        public void AddStation(EntityRef area, float2 xz)
        {
            m_Stations.Add(xz);
            m_StationAreas.Add(area);
        }

        /// <summary>Keeps the array: the caller never writes into it afterwards. An outline of fewer than two points is skipped.</summary>
        public void AddOutline(EntityRef area, float2[] outline)
        {
            if (outline == null || outline.Length < 2)
                return;
            m_Outlines.Add(outline);
            m_OutlineAreas.Add(area);
        }

        /// <summary>The same signs, stations and outlines (by reference) with the same areas, in the same order.</summary>
        public bool SameAs(SlopesideIndex other)
        {
            if (m_Signs.Count != other.m_Signs.Count || m_Stations.Count != other.m_Stations.Count || m_Outlines.Count != other.m_Outlines.Count)
                return false;
            for (int i = 0; i < m_Signs.Count; i++)
            {
                if (m_Signs.SignAt(i) != other.m_Signs.SignAt(i) || !math.all(m_Signs.PositionAt(i) == other.m_Signs.PositionAt(i)))
                    return false;
            }
            for (int i = 0; i < m_Stations.Count; i++)
            {
                if (m_StationAreas[i] != other.m_StationAreas[i] || !math.all(m_Stations[i] == other.m_Stations[i]))
                    return false;
            }
            for (int i = 0; i < m_Outlines.Count; i++)
            {
                if (m_OutlineAreas[i] != other.m_OutlineAreas[i] || !ReferenceEquals(m_Outlines[i], other.m_Outlines[i]))
                    return false;
            }
            return true;
        }

        /// <summary>The bounds of every station and outline, grown by <paramref name="reachM"/>. False without geometry.</summary>
        public bool TryGetBounds(float reachM, out float2 min, out float2 max)
        {
            min = new float2(float.PositiveInfinity);
            max = new float2(float.NegativeInfinity);
            for (int i = 0; i < m_Stations.Count; i++)
            {
                min = math.min(min, m_Stations[i]);
                max = math.max(max, m_Stations[i]);
            }
            for (int i = 0; i < m_Outlines.Count; i++)
            {
                float2[] o = m_Outlines[i];
                for (int k = 0; k < o.Length; k++)
                {
                    min = math.min(min, o[k]);
                    max = math.max(max, o[k]);
                }
            }
            min -= reachM;
            max += reachM;
            return HasGeometry;
        }

        /// <summary>Within <paramref name="reachM"/> of a station or an outline of <paramref name="area"/>.</summary>
        public bool Near(EntityRef area, float2 xz, float reachM)
        {
            for (int i = 0; i < m_Stations.Count; i++)
            {
                if (m_StationAreas[i] == area && math.distancesq(xz, m_Stations[i]) <= reachM * reachM)
                    return true;
            }
            for (int i = 0; i < m_Outlines.Count; i++)
            {
                if (m_OutlineAreas[i] == area && LiftServedRule.OutlineWithin(xz, m_Outlines[i], reachM))
                    return true;
            }
            return false;
        }

        /// <summary>Would a building at <paramref name="xz"/> count: Near for the area it joins. <paramref name="area"/> is that area also
        /// when the answer is no, and Null when no sign stands within <paramref name="tetherM"/>.</summary>
        public bool WouldCount(float2 xz, float tetherM, float reachM, out EntityRef area)
        {
            return m_Signs.TryResolve(xz, tetherM, out area, out float _) && Near(area, xz, reachM);
        }
    }
}
