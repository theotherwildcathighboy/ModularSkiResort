using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>T352f fix round (H1): the "Back side" set, tied to its area. A main (Panorama) build keeps the area's back set (its hidden set,
    /// PanoramaPasses.BackTrail / BackLift) with the geometry key it was found on; another area, a free (PanoramaSystem.Release) or a new load
    /// drops it; a Back request on a geometry the set was not found on rebuilds the main hidden set first (Fresh false). The drawn view is
    /// Back only while the shown build is a Back build of the current area that still has a back side, so the chip never says "Back side"
    /// over the whole panorama. Pure (keys, not entities): PanoramaBatch PB-keep runs it.</summary>
    public sealed class BackSideKeeper
    {
        public const int ViewPanorama = 1, ViewBack = 2;

        private readonly HashSet<long> m_Set = new HashSet<long>();
        private float[] m_Hidden = new float[0];
        private long m_Area, m_Geo, m_ShownArea;
        private bool m_Kept, m_Side, m_ShownBack, m_HasShown;

        /// <summary>The key of an entity-like (index, version) pair (the game's Entity; the host's own numbers).</summary>
        public static long Key(int index, int version) => ((long)index << 32) | (uint)version;

        /// <summary>The hidden set (OvHidden copy) the set was found on, for the Back build's subset (PanoramaSystem.SubsetOf).</summary>
        public float[] Hidden => m_Hidden;

        public void Clear()
        {
            m_Set.Clear();
            m_Hidden = new float[0];
            m_Kept = m_Side = m_ShownBack = m_HasShown = false;
            m_Area = m_Geo = m_ShownArea = 0;
        }

        /// <summary>The area the hub shows. Another area than the kept one drops the set (true: it changed).</summary>
        public bool AreaIs(long area)
        {
            if (!m_Kept && !m_HasShown || (m_Kept ? m_Area : m_ShownArea) == area)
                return false;
            Clear();
            return true;
        }

        /// <summary>A main build finished: its area, geometry key, back flag (PanoramaState.Back), hidden set and the keys of its trails and
        /// lifts (in the build's order). It is on screen only after MainShown (a refresh for a Back request may stay off it).</summary>
        public void MainBuilt(long area, long geo, bool side, float[] hidden, IList<long> trailKeys, IList<long> liftKeys)
        {
            m_Set.Clear();
            m_Area = area;
            m_Geo = geo;
            m_Kept = true;
            m_Side = side;
            m_Hidden = hidden ?? new float[0];
            for (int t = 0; t < trailKeys.Count; t++)
                if (PanoramaPasses.BackTrail(m_Hidden, t))
                    m_Set.Add(trailKeys[t]);
            for (int l = 0; l < liftKeys.Count; l++)
                if (PanoramaPasses.BackLift(m_Hidden, l))
                    m_Set.Add(liftKeys[l]);
        }

        /// <summary>A main build of the area went on screen.</summary>
        public void MainShown(long area)
        {
            m_HasShown = true;
            m_ShownArea = area;
            m_ShownBack = false;
        }

        /// <summary>A Back build of the area went on screen.</summary>
        public void BackBuilt(long area)
        {
            m_HasShown = true;
            m_ShownArea = area;
            m_ShownBack = true;
        }

        /// <summary>Was the kept set found on this area's geometry (a Back build may use it as is)?</summary>
        public bool Fresh(long area, long geo) => m_Kept && m_Area == area && m_Geo == geo;

        /// <summary>Has the area a back side with a set (the hub's panoBack, the chip)?</summary>
        public bool HasBackSide(long area) => m_Kept && m_Area == area && m_Side && m_Set.Count > 0;

        /// <summary>Was the area's set found and does it have no back side (a Back request falls back to the Panorama)?</summary>
        public bool NoBackSide(long area) => m_Kept && m_Area == area && !(m_Side && m_Set.Count > 0);

        public bool InSet(long key) => m_Set.Contains(key);

        public int SetCount => m_Set.Count;

        /// <summary>The drawn view for the hub's view field: Back only while the shown build is a Back build of this area and the area still
        /// has a back side, else Panorama.</summary>
        public int DrawnView(long area) => m_HasShown && m_ShownBack && m_ShownArea == area && HasBackSide(area) ? ViewBack : ViewPanorama;
    }
}
