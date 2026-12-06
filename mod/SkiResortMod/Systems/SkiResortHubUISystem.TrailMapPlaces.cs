// SkiResortHubUISystem.TrailMapPlaces.cs - the trail map's places (1.1 T353b, contract 85; docs research 1.1 T353-DESIGN section 2,
// T353B-PLACES-CONTRACT). BuildMap step 3d collects the selected area's places as PanoramaPlaces world records:
//   - ours: every lodge (active and inactive, not merged: Food, and Tickets when it takes arrivals, LodgeSupplyRule via IsRoadLodge),
//     the Ski School, the patrol huts and the bus depot linked to the area (CopyTopLevelLinks + the catalog's sets),
//   - the lot and garage groups of the parking census with MinLotSpaces or more spaces (P, P$ when half or more charge a fee),
//   - the vanilla hotels, clinics, restrooms and transit stops of PanoramaSystem's places scan (asked here with our places and the base).
// Bindings: places (the Plan's merged rows, map units of the box, PanoramaPlaces.PlanMergeUnits), panoPlaces (the shown panorama's visible
// rows, PanelMergeUnits), lotSpaces / streetSpaces (the area's totals). The panorama and the picture export get the same world records.
// Main thread at UIUpdate, managed copies only (the census and the scan run in their own jobs); writes nothing.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>The area's own places (KindResort records: the scan's request).</summary>
        private readonly List<float> m_MapResortRecs = new List<float>();
        /// <summary>Every world record of the area: ours, the lot groups, the scanned vanilla places (the panorama's and the export's input).</summary>
        private readonly List<float> m_MapPlaceRecs = new List<float>();
        /// <summary>The Plan's rows (PanoramaPlaces.RowStride) and the panel's rows of the shown build.</summary>
        private readonly List<float> m_MapPlaceRows = new List<float>(), m_PanoPlaceRows = new List<float>();
        private readonly List<float> m_PlaceOv = new List<float>(), m_PlaceScratch = new List<float>();
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_PlaceLodges = new List<SkiResortAttractivenessSystem.LodgeInfo>();
        private readonly List<Entity> m_PlaceTop = new List<Entity>(), m_PlaceTopSigns = new List<Entity>();
        private readonly List<ParkingGroup> m_PlaceLots = new List<ParkingGroup>();
        private float[] m_PanoPlacesFrom;
        private int m_MapLotSpaces, m_MapStreetSpaces;

        /// <summary>The trail map signature's places inputs (PanoramaPlaces.MapSignature).</summary>
        private int PlacesRevisionForMap => Panorama != null ? Panorama.PlacesRevision : 0;
        private int ParkingRevisionForMap => m_Parking != null ? m_Parking.GroupsRevision : 0;

        private void ClearPlaces()
        {
            m_MapResortRecs.Clear();
            m_MapPlaceRecs.Clear();
            m_MapPlaceRows.Clear();
            m_MapLotSpaces = m_MapStreetSpaces = 0;
        }

        /// <summary>BuildMap step 3d: the area's places (after the base area: the scan and the base row need it).</summary>
        private void BuildPlaces(Entity area)
        {
            ClearPlaces();
            if (area == Entity.Null || m_MapSize <= 0f)
                return;
            var rec = new PlaceFloats { L = m_MapResortRecs };
            // ours: the lodges (every tier, open or closed), then the school, the patrol huts and the depot of this area
            if (m_Attractiveness != null)
            {
                m_Attractiveness.CopyActiveLodgeInfo(area, m_PlaceLodges);
                AddLodgePlaces(ref rec);
                m_Attractiveness.CopyInactiveLodgeInfo(area, m_PlaceLodges);
                AddLodgePlaces(ref rec);
                m_Attractiveness.CopyTopLevelLinks(m_PlaceTop, m_PlaceTopSigns);
                for (int i = 0; i < m_PlaceTop.Count; i++)
                {
                    if (m_PlaceTopSigns[i] != area || !EntityManager.TryGetComponent(m_PlaceTop[i], out PrefabRef pr))
                        continue;
                    int role = RoleOf(pr.m_Prefab);
                    if (role != PanoramaPlaces.RoleNone && PlaceOf(m_PlaceTop[i], out float2 c, out float h))
                        PanoramaPlaces.AddPlace(ref rec, 0, PanoramaPlaces.KindResort, c, PanoramaPlaces.FactsOfRole(role, false), 0, h);
                }
            }
            float4 baseAt = !float.IsNaN(m_MapBaseAt.x) && !float.IsNaN(m_MapBaseM) ? new float4(m_MapBaseAt, m_MapBaseM, 1f) : float4.zero;
            PanoramaSystem pano = Panorama;
            pano?.RequestPlaces(m_MapResortRecs, baseAt);
            m_MapPlaceRecs.AddRange(m_MapResortRecs);
            // the lot and garage groups (each lane once per area); the street spaces count only in the total
            var all = new PlaceFloats { L = m_MapPlaceRecs };
            if (m_Parking != null)
            {
                m_Parking.CopyParkingGroups(area, m_PlaceLots, out m_MapStreetSpaces);
                foreach (ParkingGroup g in m_PlaceLots)
                {
                    m_MapLotSpaces += g.Spaces;
                    if (SkiParkingRules.HasBadge(g.Spaces))
                        PanoramaPlaces.AddPlace(ref all, 0, PanoramaPlaces.KindParking, g.At,
                            PanoramaPlaces.FactParking | (SkiParkingRules.IsPaid(g.Paid, g.Spaces) ? PanoramaPlaces.FactPaid : 0), g.Spaces, 0f);
                }
            }
            // the vanilla places of the scan for this request (none while a changed request waits: never another area's)
            if (pano != null && pano.ScannedCurrent)
            {
                float[] scanned = pano.ScannedPlaces;
                for (int at = 0; at + PanoramaPlaces.PlaceStride <= scanned.Length; at += PanoramaPlaces.PlaceStride)
                    PanoramaPlaces.AddPlace(ref all, 0, (int)scanned[at], new float2(scanned[at + 1], scanned[at + 2]), (int)scanned[at + 3],
                        (int)scanned[at + 4], scanned[at + 5]);
            }
            // the Plan's rows: each record at its box point (outside the box: not shown), merged at PlanMergeUnits
            m_PlaceOv.Clear();
            for (int at = 0; at + PanoramaPlaces.PlaceStride <= m_MapPlaceRecs.Count; at += PanoramaPlaces.PlaceStride)
            {
                float2 p = new float2(m_MapPlaceRecs[at + 1], m_MapPlaceRecs[at + 2]);
                bool inBox = p.x >= m_MapMin.x && p.y >= m_MapMin.y && p.x <= m_MapMin.x + m_MapSize && p.y <= m_MapMin.y + m_MapSize;
                int2 u = TrailMapRules.ToMap(p, m_MapMin, m_MapSize);
                m_PlaceOv.Add(m_MapPlaceRecs[at]);
                m_PlaceOv.Add(u.x);
                m_PlaceOv.Add(u.y);
                m_PlaceOv.Add(m_MapPlaceRecs[at + 3]);
                m_PlaceOv.Add(m_MapPlaceRecs[at + 4]);
                m_PlaceOv.Add(inBox ? 1f : 0f);
                m_PlaceOv.Add(baseAt.w > 0f ? math.distance(p, baseAt.xy) : -1f);
            }
            var ov = new PlaceFloats { L = m_PlaceOv };
            var rows = new PlaceFloats { L = m_MapPlaceRows };
            var scratch = new PlaceFloats { L = m_PlaceScratch };
            PanoramaPlaces.MergeRows(ref ov, 1f, 1f, PanoramaPlaces.PlanMergeUnits, ref rows, ref scratch);
        }

        private void AddLodgePlaces(ref PlaceFloats rec)
        {
            foreach (SkiResortAttractivenessSystem.LodgeInfo li in m_PlaceLodges)
                if (!li.Merged && PlaceOf(li.Lodge, out float2 c, out float h))
                    PanoramaPlaces.AddPlace(ref rec, 0, PanoramaPlaces.KindResort, c,
                        PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleLodge, SkiLodgeParkingSystem.IsRoadLodge(li)), 0, h);
        }

        /// <summary>A linked top-level building's role by the catalog's sets (school, patrol hut or HQ, bus depot).</summary>
        private int RoleOf(Entity prefab)
        {
            SkiPrefabCatalogSystem cat = m_PrefabCatalog;
            if (cat == null)
                return PanoramaPlaces.RoleNone;
            if (cat.SchoolPrefabSet != null && cat.SchoolPrefabSet.Contains(prefab))
                return PanoramaPlaces.RoleSchool;
            if (cat.PatrolPrefabSet != null && cat.PatrolPrefabSet.Contains(prefab))
                return PanoramaPlaces.RolePatrol;
            if (cat.DepotPrefabSet != null && cat.DepotPrefabSet.Contains(prefab))
                return PanoramaPlaces.RoleDepot;
            return PanoramaPlaces.RoleNone;
        }

        /// <summary>A building's footprint center (the snapshot's PanoBuilding point: the Transform plus the rotated bounds center) and its
        /// height (m). False without a Transform.</summary>
        private bool PlaceOf(Entity building, out float2 center, out float heightM)
        {
            center = float2.zero;
            heightM = 0f;
            if (!EntityManager.TryGetComponent(building, out Game.Objects.Transform tf))
                return false;
            center = tf.m_Position.xz;
            if (EntityManager.TryGetComponent(building, out PrefabRef pr) && EntityManager.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
            {
                float3 bc = Colossal.Mathematics.MathUtils.Center(g.m_Bounds);
                center = (tf.m_Position + math.rotate(tf.m_Rotation, new float3(bc.x, 0f, bc.z))).xz;
                heightM = g.m_Size.y;
            }
            return true;
        }

        /// <summary>The area's world places and parking totals into the panorama's request (the live view and the picture export).</summary>
        private void PushPlaces(PanoramaSystem pano)
        {
            for (int at = 0; at + PanoramaPlaces.PlaceStride <= m_MapPlaceRecs.Count; at += PanoramaPlaces.PlaceStride)
                pano.AddPlace((int)m_MapPlaceRecs[at], new float2(m_MapPlaceRecs[at + 1], m_MapPlaceRecs[at + 2]), (int)m_MapPlaceRecs[at + 3],
                    (int)m_MapPlaceRecs[at + 4], m_MapPlaceRecs[at + 5]);
            pano.SetParkingTotals(m_MapLotSpaces, m_MapStreetSpaces);
        }

        /// <summary>Contract 85: the panel's rows of the shown build (merged once per shown overlay).</summary>
        private List<float> PanoPlaceRows(PanoramaSystem pano)
        {
            float[] shown = pano?.ShownPlaces;
            if (shown == null)
            {
                m_PanoPlaceRows.Clear();
                m_PanoPlacesFrom = null;
                return m_PanoPlaceRows;
            }
            if (ReferenceEquals(shown, m_PanoPlacesFrom))
                return m_PanoPlaceRows;
            m_PanoPlacesFrom = shown;
            m_PlaceOv.Clear();
            m_PlaceOv.AddRange(shown);
            var ov = new PlaceFloats { L = m_PlaceOv };
            var rows = new PlaceFloats { L = m_PanoPlaceRows };
            var scratch = new PlaceFloats { L = m_PlaceScratch };
            PanoramaPlaces.MergeRows(ref ov, 1f, 1f, PanoramaPlaces.PanelMergeUnits, ref rows, ref scratch);
            return m_PanoPlaceRows;
        }

        /// <summary>bindings.ts TrailMapPlace rows (one shape: every field, every time).</summary>
        private static void WritePlaceRows(IJsonWriter writer, List<float> rows)
        {
            int n = rows != null ? rows.Count / PanoramaPlaces.RowStride : 0;
            writer.ArrayBegin((uint)n);
            for (int i = 0; i < n; i++)
            {
                int at = i * PanoramaPlaces.RowStride;
                writer.TypeBegin("SkiResortMod.TrailMapPlace");
                writer.PropertyName("x");
                writer.Write((int)rows[at]);
                writer.PropertyName("y");
                writer.Write((int)rows[at + 1]);
                writer.PropertyName("facts");
                writer.Write((int)rows[at + 2]);
                writer.PropertyName("spaces");
                writer.Write((int)rows[at + 3]);
                writer.PropertyName("members");
                writer.Write((int)rows[at + 4]);
                writer.PropertyName("kind");
                writer.Write((int)rows[at + 5]);
                writer.PropertyName("rank");
                writer.Write((int)rows[at + 7]);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
