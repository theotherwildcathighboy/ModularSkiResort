// TrailSystem.Land: the map tiles outside the city, read for the city limits rule (CityLand, pure). A tile the city does not own has
// Game.Common.Native; a purchase takes it off at once (MapTilePurchaseSystem.UnlockTile). The tile count is the cache key, so a purchase
// counts at the next call; the trail tool's start reads the tiles again, for a change that keeps the count. The same tiles keep the land object
// and its revision. When the city owns every tile, Land() is null and no caller checks anything.
// One "Trail [land]" line when the count changes. Nothing here runs at load or per frame: the tools and the trail edits ask.
// Engine notes: EngineNotes/TrailStrokeToolSystem.md (City limits)

using System.Collections.Generic;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        private EntityQuery m_LandQuery;
        private bool m_LandQueryMade;
        private CityLand m_Land;
        private int m_LandCount = -1, m_LandSaid = -1;
        private int m_LandRevision;

        /// <summary>The land outside the city, null when the city owns every map tile. Main thread; the result may go to a worker.</summary>
        internal CityLand Land()
        {
            if (!m_LandQueryMade)
            {
                m_LandQueryMade = true;
                m_LandQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Game.Areas.MapTile>(), ComponentType.ReadOnly<Game.Areas.Node>(), ComponentType.ReadOnly<Native>() },
                    None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
                });
            }
            int count = m_LandQuery.CalculateEntityCountWithoutFiltering();
            if (count == m_LandCount)
                return m_Land;
            m_LandCount = count;
            var rings = new List<float2[]>(count);
            using (NativeArray<Entity> tiles = m_LandQuery.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < tiles.Length; i++)
                    rings.Add(RunAreaEmit.ReadRing(EntityManager, tiles[i], out _));
            if (!CityLand.SameTiles(m_Land, rings))
            {
                m_Land = CityLand.Of(rings);
                m_LandRevision++;
            }
            if (count == m_LandSaid)
                return m_Land;
            m_LandSaid = count;
            Mod.Log.Info($"{Tag} [land] {count} map tile(s) outside the city: no new trail, bowl or grading there" + (m_Land == null ? " (none: no check)" : ""));
            return m_Land;
        }

        /// <summary>Changes when the set of unowned tiles changes, by a purchase or a load (the cat track solves on the old limits are stale).</summary>
        internal int LandRevision
        {
            get
            {
                Land();
                return m_LandRevision;
            }
        }

        /// <summary>The next Land() reads the tiles again. The load calls it (another city can have the same count) and the trail tool's start (one
        /// tile bought and one lost by another mod leave the count as it is). LandRevision changes only when the tiles differ.</summary>
        internal void ForgetLand()
        {
            m_LandCount = -1;
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeLandTypes()
        {
            GetComponentLookup<Game.Areas.MapTile>(isReadOnly: true);
            GetComponentLookup<Native>(isReadOnly: true);
            GetBufferLookup<Game.Areas.Node>(isReadOnly: true);
        }
    }
}
