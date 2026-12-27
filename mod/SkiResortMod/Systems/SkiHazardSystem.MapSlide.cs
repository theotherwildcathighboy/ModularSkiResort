// The resort's side of the map's avalanches (IMapSlideHost): the ground that belongs to a ski area, the weather table, and for a slide
// outside the ski areas the same look, the same debris on roads and tracks and the same way a building collapses as on a trail. A map
// slide has no trail: its key is an entity value with a negative index, used in this mod's own dictionaries only, never with the game.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem : IMapSlideHost
    {
        private const float OwnStretchM = 15f;   // a trail's line in pieces of about this length

        private readonly Dictionary<Entity, SlideLook> m_MapLooks = new Dictionary<Entity, SlideLook>();   // the map slides that are drawn
        private readonly List<Entity> m_OwnBases = new List<Entity>(), m_OwnTops = new List<Entity>();
        private readonly List<float4> m_OwnChords = new List<float4>();
        private HashSet<Entity> m_OnlyEdges;     // a map slide's roads and tracks: the debris scan reads these alone
        private bool m_FarSlide;                 // that slide ended farther than NewsReachM from every ski area

        private static bool IsMapSlide(Entity key) => key.Index < -1;

        bool IMapSlideHost.TryClimate(out MapSlideClimate c)
        {
            c = default;
            bool ok = m_SkiDays.TryHazardClimate(out c.Precip, out c.Ambient, out c.Hour, out c.BaseH, out c.Lapse, out c.Freezing);
            c.Year = m_Time.year;
            c.Revision = m_SkiDays.HazardClimateGeneration;
            return ok;
        }

        bool IMapSlideHost.DisastersOn => NaturalDisastersOn;

        void IMapSlideHost.OwnGround(List<OwnStretch> stretches, List<Entity> buildings)
        {
            foreach (TrailSystem.Entry e in m_Trails.Trails())
            {
                float2[] p = e.Shape.Pos;
                float half = 0f;
                foreach (float w in e.Shape.Width)
                    half = math.max(half, 0.5f * w);
                for (int from = 0, i = 1; i < p.Length; i++)
                    if (i == p.Length - 1 || math.distance(p[from], p[i]) >= OwnStretchM)
                    {
                        stretches.Add(new OwnStretch { A = p[from], B = p[i], HalfM = half });
                        from = i;
                    }
            }
            m_Census.CopyLiftChords(m_OwnBases, m_OwnTops, m_OwnChords);
            foreach (float4 c in m_OwnChords)
                stretches.Add(new OwnStretch { A = c.xy, B = c.zw });
            foreach (HashSet<Entity> set in new[]
                     {
                         m_PrefabCatalog.StationPrefabSet, m_PrefabCatalog.SignPrefabSet, m_PrefabCatalog.LodgePrefabSet, m_PrefabCatalog.PatrolPrefabSet,
                         m_PrefabCatalog.SchoolPrefabSet, m_PrefabCatalog.DepotPrefabSet, m_PrefabCatalog.OperationsPrefabSet,
                         m_PrefabCatalog.CannonPrefabSet,
                     })
                buildings.AddRange(set);
            using (NativeArray<Entity> merged = m_MergedQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in merged)
                    buildings.Add(e);   // the building itself: its prefab stands elsewhere in the city too
        }

        float IMapSlideHost.Integrity(Entity prefab) => IntegrityOf(prefab);

        string IMapSlideHost.NameOf(Entity building, Entity prefab) => BuildingName(building, prefab);

        bool IMapSlideHost.Busy(Entity building) => m_Riders.RidersAt(building) > 0 || EntityManager.HasComponent<SkiMergedLodge>(building);

        bool IMapSlideHost.Destroy(Entity building, Entity prefab, Entity key) => DestroyBuilding(new PathBuilding { Entity = building, Prefab = prefab }, key);

        float IMapSlideHost.Pace => PaceOf();

        void IMapSlideHost.Show(in MapSlideView v, bool cloud)
        {
            float2[] path = SlidePathRules.Cut(v.Walk, v.LengthM);
            SkiTrailSlide s = RecordOf(v);
            SlideLook look = LookOf(path, s, AvalancheLookRules.SlideNatural, v.Sides);
            look.Over = Array.Empty<TrailShape>();
            m_MapLooks[v.Key] = look;
            m_Ribbons.LayMapSlide(v.Key, look, v.StartFrame, v.Pace, v.UntilFrame);
            if (!cloud)
                return;
            BreakTrees(NameOf(v.Key), new SlideSnow(v.Zone, v.Rows), path, v.LengthM, v.HalfM, v.Size, v.StartFrame, v.Pace, SkiRecordSystem.Current?.City ?? Entity.Null, Entity.Null);
            try
            {
                SkiAvalancheCloudSystem.Current?.Request(v.Key, NameOf(v.Key), CloudPath(m_Trails.HeightFunc(waitForPending: false), v.Walk, v.LengthM), s, v.Pace);
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("Hazard [cloud] \"" + NameOf(v.Key) + "\": no cloud (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        void IMapSlideHost.Hide(Entity key)
        {
            m_MapLooks.Remove(key);
            m_Ribbons.DropMapSlide(key);
        }

        /// <summary>The stage of a map slide's look now and its pile's share, as Stage and the cleanup do it for a trail.</summary>
        internal static void StageMapSlide(ref SlideLook look, uint start, float pace, int until, uint now, out float pile)
        {
            bool moving = false;
            pile = AvalancheLookRules.Sink(HoursLeft(until, now), AvalancheLookRules.SinkHours(look.Kind, false, look.SizeClass));
            Stage(ref look, ref pile, ref moving, start, now, pace);
        }

        private static SkiTrailSlide RecordOf(in MapSlideView v) => SkiTrailSlide.New(v.Size, v.Release, v.LengthM, v.HalfM);   // SPARE-OK: in memory only

        void IMapSlideHost.LayDebris(in MapSlideView v, double hours, List<Entity> edges)
        {
            if (edges.Count == 0 || m_Disabled || !m_Armed)
                return;
            float2[] path = SlidePathRules.Cut(v.Walk, v.LengthM);
            var m = new TrailMemo
            {
                Path = path, Runout = SlidePathRules.Runout(path), HalfWidthM = v.HalfM, Snow = new SlideSnow(v.Zone, v.Rows), Slide = RecordOf(v), Anchor = 1f,
                Gate = AreaNear(path[path.Length - 1], out float away),
            };
            m_FarSlide = away >= MapSlideRules.NewsReachM;
            m_OnlyEdges = new HashSet<Entity>(edges);
            try
            {
                RoadDebrisFor(v.Key, m, hours, m_Simulation.frameIndex);
            }
            finally
            {
                m_OnlyEdges = null;
                m_FarSlide = false;
            }
        }

        /// <summary>The city's records. A slide that hit a building: one line in Today of the nearest ski area and one chirp. A city without a ski area gets the chirp alone.</summary>
        void IMapSlideHost.Tell(in MapSlideView v, Entity building, int destroyed, int damaged)
        {
            bool hit = destroyed + damaged > 0;
            Entity place = hit ? PlaceOf(building) : Entity.Null;
            SkiRecordSystem.Current?.NoteMapSlide(place, v.Size, v.LengthM, v.HalfM, destroyed);
            if (!hit)
                return;
            float2[] path = SlidePathRules.Cut(v.Walk, v.LengthM);
            Entity gate = AreaNear(path[path.Length - 1], out _);
            if (gate != Entity.Null)
                SkiResortDaySystem.Current?.NoteHazardEvent(gate, SkiDayEventKind.MapSlide, place, destroyed, total: damaged);
            SkiChirpSystem.Current?.OfferMapSlide(v.Key, place, SkiChirpRules.SlideBuildings);
        }

        /// <summary>What the player calls the place of a building: its district, else its street, else the building.</summary>
        private Entity PlaceOf(Entity building)
        {
            if (EntityManager.TryGetComponent(building, out Game.Areas.CurrentDistrict d) && d.m_District != Entity.Null && EntityManager.Exists(d.m_District))   // perf-sync-ok: once per map slide that hit a building (a few a year)
                return d.m_District;
            return EntityManager.TryGetComponent(building, out Game.Buildings.Building b) && b.m_RoadEdge != Entity.Null && EntityManager.Exists(b.m_RoadEdge)   // perf-sync-ok: once per map slide that hit a building (a few a year)
                ? StreetOf(b.m_RoadEdge) : building;
        }

        /// <summary>The ski area with the nearest trail top, and how far away that is. Null without a trail in a ski area.</summary>
        private Entity AreaNear(float2 p, out float near)
        {
            Entity gate = Entity.Null;
            near = float.MaxValue;
            foreach (TrailMemo m in m_Memo.Values)
            {
                float d = math.distance(m.Top, p);
                if (m.Gate == Entity.Null || d >= near)
                    continue;
                near = d;
                gate = m.Gate;
            }
            return gate;
        }
    }
}
