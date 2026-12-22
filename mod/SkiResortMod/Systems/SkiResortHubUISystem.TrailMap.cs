// SkiResortHubUISystem.TrailMap.cs - the hub's trail map.
// Binding `trailMap` (bindings.ts TrailMapState, one shape: every field, every time): open (C# owns it, so a harness scenario can show it),
// ready, the box (minX, minZ, sizeM: the square the map shows, TrailMapRules.Box), the hillshade (grid cells per side, shade: one digit per
// cell from the north edge), trails (the selected area's runs: a corridor trail as its simplified spine, a bowl and a 1.0.x run area as
// their outline loop; name, band and grade for the NA / European color, kind, open state, thin and icy stretches along a spine in
// permille), lifts (base and top in map units, status), spots (the spot heights, TrailMapRules.PickSpots over the
// summit in the box, the lowest lift base and the lift tops highest first, each in map units with its height in m and kind) and more (rows
// past the caps). The shade is one base-36 character per cell (TrailMapRules.Shade: tone x bands + band).
// Relief = the live:// URL of TrailMapReliefSystem's texture of this box ("" while it has none: the UI draws the cells);
// the hub asks for it whenever the box moves or the map opens (trees and water may have changed). Trigger trailMapReliefFailed: the UI
// could not show the image (error or no load in time); the relief system logs one line and the cells draw for the rest of the load.
// Relief is the URL while the relief is on (not only when the texture holds this box); reliefMinX / reliefMinZ /
// reliefSizeM = the box the texture holds (size 0 before the first build: the UI draws plain paper), so the UI places the image by its own
// box and a box change shows the old image in place until the new one lands (no flash of the cells fallback); reliefLayers = what it draws
// for the legend (1 forest, 2 water). The hub polls the relief system before it writes, so the upload and its box reach the UI together.
// View (0 Plan, the default each load; 1 Panorama, trigger trailMapView), pano = the live:// URL of
// PanoramaSystem's painted view while one is shown ("" otherwise: the UI shows Plan), panoState (bindings.ts TRAIL_MAP_PANO_STATE),
// panoLines (per trail and lift of the shown build: kind, index, name, band, entity, pts = x, y, flags triples in map units over the
// image) and panoSpots (summit and base: kind, x, y, m, visible). The UI places the text on them (the lines are baked into the image).
// Trigger trailMapPanoFailed: the UI could not show the image; the panorama turns off for this load and the map shows Plan.
// Places (the Plan's merged place rows), panoPlaces (the panel's rows of the
// shown build), lotSpaces / streetSpaces (the area's parking). The map signature holds the grading scheme and the unit setting.
// Trigger trailMapOpen(bool). Labels on the map send the existing focusRun / focusLift. The map closes with the hub.
// Built only while open and observed: on a stats or trail change, at most every RebuildFrames; the hillshade only when the box moved.
// Reads on the main thread at UIUpdate (stats rows, TrailSystem's cache, the catalog's outlines, the terrain heights); writes nothing.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>Frames between two rebuilds while something moved (the snow marks and open states change every stats pass).</summary>
        private const int TrailMapRebuildFrames = 30;

        private sealed class MapTrail
        {
            public Entity Entity;
            public string Name;
            public int Band, Kind, TrailKind, OpenState, Number, ParkSize;
            public bool DefaultName;
            public float GradePct, WidthM;
            public bool Loop;
            public readonly List<int> Pts = new List<int>();
            public readonly List<int> Thin = new List<int>();
            public readonly List<int> Icy = new List<int>();
        }

        /// <summary>bindings.ts TRAIL_MAP_SPOT: what a spot height marks.</summary>
        private const int SpotSummit = 0, SpotBase = 1, SpotLiftTop = 2, SpotLow = 3;

        private struct MapSpot
        {
            public int2 Pts;
            public float M;
            public int Kind;
        }

        private struct MapLift
        {
            public Entity Entity, Top;
            public string Name;
            public int4 Pts;
            public int Status;
        }

        private struct MapBase
        {
            public Entity Entity;
            public string Name;
            public List<List<int>> Lines;
        }

        /// <summary>The shown area's bases (SkiBaseAreaSystem): outline and name only. The base height above (m_MapBaseM) is not read from them.</summary>
        private readonly List<MapBase> m_MapBases = new List<MapBase>();
        private SkiBaseAreaSystem m_BaseAreas;

        private RawValueBinding m_TrailMapBinding;
        private bool m_TrailMapOpen, m_TrailMapReady;
        private float2 m_MapMin;
        private float m_MapSize;
        private string m_MapShade = "";
        private float2 m_ShadeMin = new float2(float.NaN, float.NaN);
        private float m_ShadeSize = float.NaN;
        /// <summary>The summit in the box from the shade's heights (x, z, height; NaN height = none), rebuilt with the shade.</summary>
        private float3 m_MapPeak = new float3(0f, 0f, float.NaN);
        /// <summary>The area's summit and base for the map's stats (m): the highest and lowest point of its trails and lift
        /// stations (NaN without any).</summary>
        private float m_MapTopM = float.NaN, m_MapLowM = float.NaN;
        /// <summary>where the area's summit and base values are measured on the map: the highest and the lowest point of its piste
        /// trails (world xz, NaN = none). The panorama puts its Summit and Base markers there.</summary>
        private float2 m_MapTopAt = new float2(float.NaN), m_MapLowAt = new float2(float.NaN);
        /// <summary>the base area (TrailMapRules.BaseArea): the lowest lift bottom of the cluster where most lifts start, its
        /// point (world xz) and height (m); NaN = none. The frame, the Plan, the panorama and the poster read it as "Base". The hub's Vertical
        /// stays summit to lowest trail point (it drives the attraction factor). m_MapPeaks: up to two secondary peaks (x, z, m).</summary>
        private float m_MapBaseM = float.NaN;
        private float2 m_MapBaseAt = new float2(float.NaN);
        private readonly List<float3> m_MapPeaks = new List<float3>();
        /// <summary>Where each picked trail's points start in m_MapScratchPts (BuildMap).</summary>
        private readonly List<int> m_MapTrailStart = new List<int>();
        private readonly List<MapSpot> m_MapSpots = new List<MapSpot>();
        private readonly List<int2> m_MapSpotPts = new List<int2>();
        private int m_MapMore;
        private readonly List<MapTrail> m_MapTrails = new List<MapTrail>();
        private readonly List<MapLift> m_MapLifts = new List<MapLift>();
        private readonly List<float2> m_MapScratchPts = new List<float2>();
        private readonly List<int> m_MapKeep = new List<int>();
        private readonly List<int2> m_MapRuns = new List<int2>();
        private readonly List<float2[]> m_MapGeom = new List<float2[]>();
        private long m_MapSignature = long.MinValue;
        private int m_MapBuiltFrame = int.MinValue;
        private bool m_MapWasActive;
        private ErrorLatch m_MapFailed;
        /// <summary>the box's height range from the shade grid (the relief's bands), a forced relief build at the next BuildMap (the map
        /// was opened), the relief revision last pushed.</summary>
        private float2 m_MapRange = new float2(float.NaN, float.NaN);
        private bool m_MapReliefForce;
        private int m_MapReliefRevision = int.MinValue;
        private TrailMapReliefSystem m_Relief;

        private TrailMapReliefSystem Relief => m_Relief ?? (m_Relief = World.GetExistingSystemManaged<TrailMapReliefSystem>());

        /// <summary>The map view (bindings.ts TRAIL_MAP_VIEW): Plan (the default each load) or Panorama. Never saved.
        /// Back side: the panorama of the area's back set only (BackSideKeeper: tied to the area, dropped on another area or a
        /// free, refreshed on new geometry), offered while this area's last Panorama build found a back side (panoBack). The written view is
        /// the drawn one: Back only while the Back side of this area is on screen.</summary>
        private const int MapViewPlan = 0, MapViewPanorama = 1, MapViewBack = 2;
        private int m_MapView;
        private bool m_MapPanoForce;
        private int m_MapPanoRevision = int.MinValue;
        private PanoramaSystem m_Panorama;

        private PanoramaSystem Panorama => m_Panorama ?? (m_Panorama = World.GetExistingSystemManaged<PanoramaSystem>());

        private void OnTrailMapView(int view) => Trigger("trailMapView", new Request { Kind = RequestKind.TrailMapView, Int = view });

        private void OnTrailMapPanoFailed() => Trigger("trailMapPanoFailed", new Request { Kind = RequestKind.TrailMapPanoFailed });

        private void ApplyTrailMapView(int view, string source)
        {
            view = view == MapViewPanorama ? MapViewPanorama : view == MapViewBack ? MapViewBack : MapViewPlan;
            if (view == m_MapView)
            {
                LastTriggerText = $"trailMapView({view}): no change";
                return;
            }
            m_MapView = view;
            m_MapSignature = long.MinValue;   // rebuild at the next push
            m_MapPanoForce |= view != MapViewPlan;
            if (view == MapViewPlan)
                Panorama?.Release();
            Mod.Log.Info($"Hub [trail map] view {(view == MapViewPanorama ? "Panorama" : view == MapViewBack ? "Back side" : "Plan")} ({source})");
            LastTriggerText = $"trailMapView({view})";
            m_TrailMapBinding?.Update();
        }

        private void ApplyTrailMapPanoFailed(string source)
        {
            Panorama?.UiFailed(source);
            m_MapView = MapViewPlan;
            LastTriggerText = "trailMapPanoFailed";
            m_TrailMapBinding?.Update();
        }

        private void OnTrailMapOpen(bool open) => Trigger("trailMapOpen", new Request { Kind = RequestKind.TrailMapOpen, Bool = open });

        /// <summary>The map's relief image failed in the UI.</summary>
        private void OnTrailMapReliefFailed() => Trigger("trailMapReliefFailed", new Request { Kind = RequestKind.TrailMapReliefFailed });

        private void ApplyTrailMapReliefFailed(string source)
        {
            Relief?.UiFailed(source);
            LastTriggerText = "trailMapReliefFailed";
            m_TrailMapBinding?.Update();
        }

        private void ApplyTrailMapOpen(bool open, string source)
        {
            if (m_TrailMapOpen == open)
            {
                LastTriggerText = $"trailMapOpen({open}): no change";
                return;
            }
            m_TrailMapOpen = open;
            m_MapSignature = long.MinValue;   // rebuild at the next push
            m_MapReliefForce |= open;         // a fresh relief (trees, water) each time the map opens
            m_MapPanoForce |= open;           // a fresh panorama each time the map opens in Panorama
            if (!open)
                Panorama?.Release();
            Mod.Log.Info($"Hub [trail map] {(open ? "open" : "closed")} ({source})");
            LastTriggerText = $"trailMapOpen({open})";
            m_TrailMapBinding?.Update();
        }

        /// <summary>The map closes with the hub.</summary>
        private void CloseTrailMapWithHub()
        {
            if (m_TrailMapOpen)
                ApplyTrailMapOpen(false, "hub closed");
        }

        /// <summary>Whether the stats rows must stay built for the map (PushPanelData's Demand).</summary>
        private bool TrailMapNeedsStats => m_TrailMapOpen && m_TrailMapBinding != null && m_TrailMapBinding.active;

        /// <summary>`trailMap`: rebuilds and pushes while open and observed, when a row or a trail changed (at most every
        /// TrailMapRebuildFrames), or right after a subscribe.</summary>
        private void PushTrailMap()
        {
            if (m_TrailMapBinding == null)
                return;
            bool active = m_TrailMapBinding.active;
            if (!active)
            {
                m_MapWasActive = false;
                return;
            }
            if (!m_TrailMapOpen)
            {
                if (!m_MapWasActive || m_TrailMapReady)
                {
                    ClearMap();
                    m_TrailMapBinding.Update();
                }
                m_MapWasActive = true;
                return;
            }
            TrailSystem trails = Trails;
            // the grading scheme and the unit setting are in the signature (a switch with the map open repainted nothing:
            // the panel's lines keep the old ink until a trail changed), and so are the places scan and the parking groups
            long sig = PanoramaPlaces.MapSignature(m_Stats.RunsRevision, m_Stats.RunLiveRevision, m_Stats.LiftsRevision, trails != null ? trails.Version : 0,
                m_SelectedResort.Index, m_SelectedResort.Version, (int)DisplayState.Scheme, DisplayState.Packed, PlacesRevisionForMap, ParkingRevisionForMap);
            m_BaseAreas = m_BaseAreas ?? World.GetExistingSystemManaged<SkiBaseAreaSystem>();
            sig = unchecked(sig * 31L + (m_BaseAreas != null ? m_BaseAreas.Revision : 0));
            int frame = UnityEngine.Time.frameCount;
            // the relief texture of this box got built (or turned off): push the URL (one re-serialize per build, not per frame).
            // Poll first, so a build that finished on the workers is uploaded now and its box goes out in this frame's push.
            TrailMapReliefSystem relief = Relief;
            relief?.Poll();
            if (relief != null && relief.Revision != m_MapReliefRevision)
            {
                m_MapReliefRevision = relief.Revision;
                if (m_MapWasActive)
                    m_TrailMapBinding.Update();
            }
            // the panorama the same way (a build shown, being painted, or off for this load)
            PanoramaSystem pano = Panorama;
            pano?.Poll();
            pano?.KeepPlaces();   // the places scan refreshes while the map is open
            if (pano != null && pano.Revision != m_MapPanoRevision)
            {
                m_MapPanoRevision = pano.Revision;
                if (pano.State == PanoramaSystem.StateFailed)
                    m_MapView = MapViewPlan;
                else if (m_MapView == MapViewBack && pano.NoBackSide(PanoramaSystem.KeyOf(m_SelectedResort)))
                {
                    // the area's fresh set has no back side any more: the Back side view turns to Panorama
                    m_MapView = MapViewPanorama;
                    m_MapSignature = long.MinValue;
                    Mod.Log.Info("Hub [trail map] view Panorama (the area has no back side now)");
                }
                if (m_MapWasActive)
                    m_TrailMapBinding.Update();
            }
            // the picture export's status (saving, saved, failed)
            if (TrailMapExportChanged() && m_MapWasActive)
                m_TrailMapBinding.Update();
            // long: m_MapBuiltFrame starts at int.MinValue, and the int difference overflowed to a negative number, so a map opened while the
            // binding was already observed (the header button reads trailMap.open) never built ("Drawing the map" for good).
            bool due = !m_MapWasActive || (sig != m_MapSignature && (long)frame - m_MapBuiltFrame >= TrailMapRebuildFrames);
            m_MapWasActive = true;
            if (!due)
                return;
            m_MapSignature = sig;
            m_MapBuiltFrame = frame;
            try
            {
                BuildMap(trails);
            }
            catch (System.Exception e)
            {
                // The map is a view: a failed build shows an empty map and keeps the hub running (HandleException would disable it).
                ClearMap();
                if (m_MapFailed.Take())
                    Mod.Log.Error($"!!! Hub [trail map] build EXCEPTION — the map shows nothing; logged once per load. Please report this stack:\n{e}");
            }
            m_TrailMapBinding.Update();
        }

        private void ClearMap()
        {
            m_TrailMapReady = false;
            m_MapTrails.Clear();
            m_MapLifts.Clear();
            m_MapSpots.Clear();
            m_MapBases.Clear();
            m_MapTopM = m_MapLowM = float.NaN;
            m_MapTopAt = m_MapLowAt = m_MapBaseAt = new float2(float.NaN);
            m_MapBaseM = float.NaN;
            m_MapPeaks.Clear();
            m_MapTrailStart.Clear();
            m_MapMore = 0;
            ClearPlaces();   // 
        }

        private void BuildMap(TrailSystem trails)
        {
            ClearMap();
            m_MapScratchPts.Clear();
            m_MapGeom.Clear();
            Entity area = m_SelectedResort;
            TrailSnowSystem snow = World.GetExistingSystemManaged<TrailSnowSystem>();
            int more = 0;
            // 1) the runs of the area: geometry in meters first (the box needs all of it)
            var picked = new List<int>();
            for (int i = 0; i < m_Stats.RunCount; i++)
            {
                RunStats r = m_Stats.GetRun(i);
                if (r.Sign != area)   // the Not linked view (Null) maps the unlinked runs
                    continue;
                float2[] geom = null;
                bool loop = true;
                bool corridor = r.TrailKind == TrailRules.TrailGroomed || r.TrailKind == TrailRules.TrailNatural || r.TrailKind == TrailRules.TrailCatTrack;
                if (corridor && trails != null && trails.IsLiveTrail(r.Entity))
                {
                    geom = trails.ShapeOf(r.Entity).Pos;
                    loop = false;
                }
                else if (((IRunSource)m_Catalog).TryGet(r.Entity, out RunSourceView v) && v.Outline != null && v.Outline.Length >= 3)
                {
                    geom = v.Outline;
                }
                if (geom == null || geom.Length < 2)
                    continue;
                if (picked.Count >= TrailMapRules.MaxTrails)
                {
                    more++;
                    continue;
                }
                picked.Add(i);
                m_MapTrailStart.Add(m_MapScratchPts.Count);
                m_MapGeom.Add(geom);
                m_MapTrails.Add(new MapTrail { Loop = loop });
                for (int k = 0; k < geom.Length; k++)
                    m_MapScratchPts.Add(geom[k]);
            }
            // 2) the area's lifts with both stations
            List<float4> liftEnds = m_MapLiftEnds;   // kept for the export
            liftEnds.Clear();
            var liftHeights = new List<float2>();   // base, top station height (m)
            for (int i = 0; i < m_Stats.LiftCount; i++)
            {
                LiftStats l = m_Stats.GetLift(i);
                if (l.Sign != area)
                    continue;
                if (!l.HasBase || !l.HasTop || !EntityManager.TryGetComponent(l.Entity, out Game.Objects.Transform a) ||
                    !EntityManager.TryGetComponent(l.Top, out Game.Objects.Transform b))
                    continue;
                if (m_MapLifts.Count >= TrailMapRules.MaxLifts)
                {
                    more++;
                    continue;
                }
                m_MapLifts.Add(new MapLift { Entity = l.Entity, Top = l.Top, Name = l.Name ?? "", Status = l.Status });
                liftEnds.Add(new float4(a.m_Position.xz, b.m_Position.xz));
                liftHeights.Add(new float2(a.m_Position.y, b.m_Position.y));
                m_MapScratchPts.Add(a.m_Position.xz);
                m_MapScratchPts.Add(b.m_Position.xz);
            }
            m_MapMore = more;
            if (!TrailMapRules.Box(m_MapScratchPts, out m_MapMin, out m_MapSize))
            {
                m_TrailMapReady = true;   // an empty area: the map says so
                m_MapShade = "";
                return;
            }
            // 3) map units
            float tol = m_MapSize * TrailMapRules.SimplifyShare;
            for (int t = 0; t < m_MapTrails.Count; t++)
            {
                RunStats r = m_Stats.GetRun(picked[t]);
                RunLiveStats live = picked[t] < m_Stats.RunLiveCount ? m_Stats.GetRunLive(picked[t]) : default;
                MapTrail mt = m_MapTrails[t];
                mt.Entity = r.Entity;
                mt.Name = r.Name ?? "";
                mt.Band = r.Band;
                mt.GradePct = r.GradePct;
                mt.Kind = r.Kind;
                mt.TrailKind = r.TrailKind;
                mt.Number = r.Number;
                mt.DefaultName = r.DefaultName;
                mt.ParkSize = r.Park ? r.ParkSize : 0;   // 
                // a trail the player closed draws closed (hollow), whatever its snow says
                mt.OpenState = r.Closed ? (int)RunOpenState.Closed : live.Entity == r.Entity ? live.OpenState : -1;
                float2[] geom = m_MapGeom[t];
                TrailMapRules.Simplify(geom, tol, TrailMapRules.MaxPointsPerTrail, m_MapKeep);
                for (int k = 0; k < m_MapKeep.Count; k++)
                {
                    int2 p = TrailMapRules.ToMap(geom[m_MapKeep[k]], m_MapMin, m_MapSize);
                    mt.Pts.Add(p.x);
                    mt.Pts.Add(p.y);
                }
                mt.WidthM = 0f;
                if (!mt.Loop && trails != null)
                {
                    TrailShape shape = trails.ShapeOf(r.Entity);
                    float sum = 0f;
                    for (int k = 0; k < shape.Count; k++)
                        sum += shape.Width[k];
                    mt.WidthM = shape.Count > 0 ? sum / shape.Count : 0f;
                    if (snow?.ModelOf(r.Entity) is TrailSnowModel tm && tm.Count > 0)
                    {
                        int bare = TrailMapRules.Stretches(tm.Flags, tm.Count, TrailSnowRules.SegBare, m_MapRuns);
                        if (bare > 0 && bare < tm.Count)   // as SnowMarks: a trail bare end to end is simply closed
                            AddPermille(mt.Thin, m_MapRuns, tm.Count);
                        TrailMapRules.Stretches(tm.Flags, tm.Count, TrailSnowRules.SegIcy, m_MapRuns);
                        AddPermille(mt.Icy, m_MapRuns, tm.Count);
                    }
                }
            }
            for (int i = 0; i < m_MapLifts.Count; i++)
            {
                MapLift ml = m_MapLifts[i];
                int2 a = TrailMapRules.ToMap(liftEnds[i].xy, m_MapMin, m_MapSize), b = TrailMapRules.ToMap(liftEnds[i].zw, m_MapMin, m_MapSize);
                ml.Pts = new int4(a, b);
                m_MapLifts[i] = ml;
            }
            // 3b) the area's summit and base, ONE definition (the hub's Mountain values). The values are the area row's
            // (ResortStats.SummitM / BaseM: the highest and lowest run height, so Vertical = summit - base). They go to the frame, the
            // panorama's Summit / Base labels and the poster. The markers sit where the values are measured: the highest and lowest point
            // of the area's piste trails (cat tracks are left out of the hub's vertical, so of these too).
            m_MapTopM = m_MapLowM = float.NaN;
            if (m_Stats.TryGetResort(area, out ResortStats rs) && rs.VerticalM >= 0f && !float.IsNaN(rs.SummitM) && !float.IsNaN(rs.BaseM))
            {
                m_MapTopM = rs.SummitM;
                m_MapLowM = rs.BaseM;
            }
            float[] th = trails != null && m_MapScratchPts.Count > 0 ? trails.HeightsAt(m_MapScratchPts.ToArray()) : null;
            if (!float.IsNaN(m_MapTopM) && th != null)
            {
                float hi = float.NegativeInfinity, lo = float.PositiveInfinity;
                for (int t = 0; t < m_MapTrails.Count; t++)
                {
                    RunStats rt = m_Stats.GetRun(picked[t]);
                    if (RunFeatures.FromKind(rt.Kind).IsCatTrack || rt.TrailKind == TrailRules.TrailCatTrack)
                        continue;
                    int end = m_MapTrailStart[t] + m_MapGeom[t].Length;
                    for (int k = m_MapTrailStart[t]; k < end && k < th.Length; k++)
                    {
                        if (!math.isfinite(th[k]))
                            continue;
                        if (th[k] > hi) { hi = th[k]; m_MapTopAt = m_MapScratchPts[k]; }
                        if (th[k] < lo) { lo = th[k]; m_MapLowAt = m_MapScratchPts[k]; }
                    }
                }
            }
            // 3c) the base area (call 1) and the secondary peaks (call 10). "Base" is where most lifts start (with the road lodges and the
            // Welcome Sign), not the lowest trail point; the lowest point keeps its own quiet height when it lies 100 ft or more below (call 2).
            m_MapBaseM = float.NaN;
            m_MapBaseAt = new float2(float.NaN);
            m_MapPeaks.Clear();
            if (!float.IsNaN(m_MapTopM))
            {
                m_MapBaseM = m_MapLowM;   // no lift: today's lowest trail point
                m_MapBaseAt = m_MapLowAt;
                if (liftHeights.Count > 0)
                {
                    var bottoms = new List<float2>(liftHeights.Count);
                    var bottomM = new List<float>(liftHeights.Count);
                    var topsAt = new List<float2>(liftHeights.Count);
                    var topM = new List<float>(liftHeights.Count);
                    for (int i = 0; i < liftHeights.Count; i++)
                    {
                        bottoms.Add(liftEnds[i].xy);
                        bottomM.Add(liftHeights[i].x);
                        topsAt.Add(liftEnds[i].zw);
                        topM.Add(liftHeights[i].y);
                    }
                    var lodgePts = new List<float2>();
                    var infos = new List<SkiResortAttractivenessSystem.LodgeInfo>();
                    m_Attractiveness?.CopyActiveLodgeInfo(area, infos);
                    foreach (SkiResortAttractivenessSystem.LodgeInfo li in infos)
                        if (!li.Merged && SkiLodgeParkingSystem.IsRoadLodge(li) && EntityManager.TryGetComponent(li.Lodge, out Game.Objects.Transform lt))
                            lodgePts.Add(lt.m_Position.xz);
                    bool hasSign = EntityManager.TryGetComponent(area, out Game.Objects.Transform st);
                    int anchor = TrailMapRules.BaseArea(bottoms, bottomM, lodgePts, hasSign, hasSign ? st.m_Position.xz : float2.zero, m_MapKeep, out _);
                    if (anchor >= 0)
                    {
                        m_MapBaseM = bottomM[anchor];
                        m_MapBaseAt = bottoms[anchor];
                    }
                    var peaks = new List<int>();
                    TrailMapRules.SecondaryPeaks(topsAt, topM, m_MapTopAt, m_MapTopM, m_MapBaseM, peaks);
                    foreach (int k in peaks)
                        m_MapPeaks.Add(new float3(topsAt[k], topM[k]));
                }
            }
            // 3d) the area's places (ours, the lot groups, the scanned vanilla places) and the Plan's rows
            BuildPlaces(area);
            // 4) the hillshade, only when the box moved
            if (!m_ShadeMin.Equals(m_MapMin) || m_ShadeSize != m_MapSize)
            {
                m_ShadeMin = m_MapMin;
                m_ShadeSize = m_MapSize;
                m_MapShade = BuildShade(trails) ?? "";
            }
            // 4b) the relief texture of this box: built off the main frame by TrailMapReliefSystem; the cells stay the fallback
            Relief?.Request(m_MapMin, m_MapSize, m_MapRange.x, m_MapRange.y, m_MapReliefForce);
            m_MapReliefForce = false;
            // 4c) the painted panorama of the same trails and lifts (PanoramaSystem; rebuilt only when they or the box changed)
            if (m_MapView != MapViewPlan && Panorama != null)
            {
                PanoramaSystem pano = Panorama;
                pano.BeginInput();
                bool eu = DisplayState.Scheme == GradeScheme.European;   // the line ink follows the marks' grading scheme
                // the whole area goes in; the Back side view paints the area's back set (the
                // panorama keeps it per area and refreshes it on new geometry). Another area drops the last one's set: the Back side view
                // turns to Panorama (the new area's own set comes with its main build).
                long areaKey = PanoramaSystem.KeyOf(area);
                if (pano.AreaIs(areaKey) && m_MapView == MapViewBack)
                {
                    m_MapView = MapViewPanorama;
                    Mod.Log.Info("Hub [trail map] view Panorama (another area: the back set was the last area's)");
                }
                for (int t = 0; t < m_MapTrails.Count; t++)
                {
                    MapTrail mt = m_MapTrails[t];
                    TrailMarkAndInk(mt, eu, out _, out _, out int ink);
                    pano.AddTrail(m_MapGeom[t], mt.Loop, mt.TrailKind, mt.Band, mt.WidthM, mt.Name, mt.Entity, ink);
                }
                for (int i = 0; i < m_MapLifts.Count; i++)
                    pano.AddLift(liftEnds[i].xy, liftEnds[i].zw, m_MapLifts[i].Name, m_MapLifts[i].Entity);
                PushAreaPoints(pano);
                PushPlaces(pano);   // 
                pano.Commit(m_MapMin, m_MapSize, m_MapPanoForce, m_MapView == MapViewBack, areaKey);
                m_MapPanoForce = false;
            }
            // 5) spot heights: the summit, the base (the base area), the lowest trail point's quiet height when it lies 100 ft or more
            // below the base, then the secondary peaks (lift tops); TrailMapRules.PickSpots keeps them apart
            var cands = new List<MapSpot>();
            // the summit and base spots are the area's (the hub's Mountain values, at the points they are measured from), so the
            // plan's heights, the frame, the panorama and the poster read one number. The base is the base area's lowest lift bottom.
            // Without them (no run height): the terrain peak and the lowest lift base as before.
            bool areaSpots = !float.IsNaN(m_MapTopM) && !float.IsNaN(m_MapTopAt.x) && !float.IsNaN(m_MapBaseM) && !float.IsNaN(m_MapBaseAt.x);
            if (areaSpots)
            {
                cands.Add(new MapSpot { Pts = TrailMapRules.ToMap(m_MapTopAt, m_MapMin, m_MapSize), M = m_MapTopM, Kind = SpotSummit });
                cands.Add(new MapSpot { Pts = TrailMapRules.ToMap(m_MapBaseAt, m_MapMin, m_MapSize), M = m_MapBaseM, Kind = SpotBase });
                if (TrailMapRules.ShowLowMark(m_MapLowM, m_MapBaseM) && !float.IsNaN(m_MapLowAt.x))
                    cands.Add(new MapSpot { Pts = TrailMapRules.ToMap(m_MapLowAt, m_MapMin, m_MapSize), M = m_MapLowM, Kind = SpotLow });
                foreach (float3 pk in m_MapPeaks)
                    cands.Add(new MapSpot { Pts = TrailMapRules.ToMap(pk.xy, m_MapMin, m_MapSize), M = pk.z, Kind = SpotLiftTop });
            }
            else
            {
                if (!float.IsNaN(m_MapPeak.z))
                    cands.Add(new MapSpot { Pts = TrailMapRules.ToMap(m_MapPeak.xy, m_MapMin, m_MapSize), M = m_MapPeak.z, Kind = SpotSummit });
                int low = -1;
                for (int i = 0; i < liftHeights.Count; i++)
                    if (low < 0 || liftHeights[i].x < liftHeights[low].x)
                        low = i;
                if (low >= 0)
                    cands.Add(new MapSpot { Pts = m_MapLifts[low].Pts.xy, M = liftHeights[low].x, Kind = SpotBase });
                var tops = new List<int>();
                for (int i = 0; i < liftHeights.Count; i++)
                    tops.Add(i);
                tops.Sort((x, y) => liftHeights[y].y.CompareTo(liftHeights[x].y) != 0 ? liftHeights[y].y.CompareTo(liftHeights[x].y) : x.CompareTo(y));
                foreach (int i in tops)
                    cands.Add(new MapSpot { Pts = m_MapLifts[i].Pts.zw, M = liftHeights[i].y, Kind = SpotLiftTop });
            }
            m_MapSpotPts.Clear();
            foreach (MapSpot c in cands)
                m_MapSpotPts.Add(c.Pts);
            TrailMapRules.PickSpots(m_MapSpotPts, m_MapKeep, areaSpots ? TrailMapRules.SpotCapPlan : TrailMapRules.SpotCap);
            foreach (int k in m_MapKeep)
                m_MapSpots.Add(cands[k]);
            AddMapBases(area);
            m_TrailMapReady = true;
        }

        private void AddMapBases(Entity area)
        {
            ResortBases resort = m_BaseAreas?.Of(area);
            for (int i = 0; resort != null && i < resort.Bases.Count; i++)
            {
                List<List<int>> lines = TrailMapRules.OutlineOnMap(resort.Outlines[i], m_MapMin, m_MapSize);
                if (lines.Count > 0)
                    m_MapBases.Add(new MapBase { Entity = resort.Anchors[i], Name = SkiBaseAreaSystem.NameOf(resort.Bases[i]), Lines = lines });
            }
        }

        /// <summary>hands the panorama the area's points: the summit, the base area, the lowest trail point (its quiet height only when
        /// it lies 100 ft or more below the base) and the secondary peaks. The poster and the panel read the same.</summary>
        private void PushAreaPoints(PanoramaSystem pano)
        {
            bool low = TrailMapRules.ShowLowMark(m_MapLowM, m_MapBaseM);
            pano.SetAreaPoints(m_MapTopAt, m_MapTopM, m_MapBaseAt, m_MapBaseM, low ? m_MapLowAt : new float2(float.NaN), low ? m_MapLowM : float.NaN, m_MapPeaks);
        }

        private static void AddPermille(List<int> into, List<int2> runs, int count)
        {
            for (int k = 0; k < runs.Count; k++)
            {
                into.Add(TrailMapRules.Permille(runs[k].x, count));
                into.Add(TrailMapRules.Permille(runs[k].y, count));
            }
        }

        private string BuildShade(TrailSystem trails)
        {
            if (trails == null)
                return null;
            int cells = TrailMapRules.ShadeCells, n1 = cells + 1;
            float cell = m_MapSize / cells;
            var pts = new float2[n1 * n1];
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    pts[r * n1 + c] = new float2(m_MapMin.x + c * cell, m_MapMin.y + m_MapSize - r * cell);   // row 0 = the north edge
            float[] h = trails.HeightsAt(pts);
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; h != null && i < h.Length; i++)
            {
                lo = math.min(lo, h[i]);
                hi = math.max(hi, h[i]);
            }
            m_MapRange = h != null && h.Length > 0 ? new float2(lo, hi) : new float2(float.NaN, float.NaN);
            m_MapPeak = TrailMapRules.Peak(h, n1, out int peak) ? new float3(pts[peak], h[peak]) : new float3(0f, 0f, float.NaN);
            return TrailMapRules.Shade(h, cells, cell);
        }

        /// <summary>bindings.ts TrailMapState (one shape: every field, every time).</summary>
        private void WriteTrailMap(IJsonWriter writer)
        {
            bool ready = m_TrailMapOpen && m_TrailMapReady;
            writer.TypeBegin("SkiResortMod.TrailMapState");
            writer.PropertyName("open");
            writer.Write(m_TrailMapOpen);
            writer.PropertyName("ready");
            writer.Write(ready);
            writer.PropertyName("minX");
            writer.Write(Fin(ready ? m_MapMin.x : 0f));
            writer.PropertyName("minZ");
            writer.Write(Fin(ready ? m_MapMin.y : 0f));
            writer.PropertyName("sizeM");
            writer.Write(Fin(ready ? m_MapSize : 0f));
            writer.PropertyName("grid");
            writer.Write(TrailMapRules.ShadeCells);
            writer.PropertyName("shade");
            writer.Write(ready ? m_MapShade ?? "" : "");
            TrailMapReliefSystem reliefSys = ready && m_MapSize > 0f ? Relief : null;
            string reliefUrl = reliefSys?.Url ?? "";
            bool reliefOn = reliefUrl.Length > 0;
            writer.PropertyName("relief");
            writer.Write(reliefUrl);
            writer.PropertyName("reliefMinX");
            writer.Write(Fin(reliefOn ? reliefSys.ShownMin.x : 0f));
            writer.PropertyName("reliefMinZ");
            writer.Write(Fin(reliefOn ? reliefSys.ShownMin.y : 0f));
            writer.PropertyName("reliefSizeM");
            writer.Write(Fin(reliefOn ? reliefSys.ShownSize : 0f));
            writer.PropertyName("reliefLayers");
            writer.Write(reliefOn ? reliefSys.Layers : 0);
            // the panorama view (one shape: every field, every time; empty arrays and "" in Plan or before the first build)
            PanoramaSystem panoShown = ShownPanorama(ready);
            // the drawn view: Back only while the shown build is the Back side of this area (the chip never says
            // "Back side" over the whole panorama or another area's)
            long areaKey = PanoramaSystem.KeyOf(m_SelectedResort);
            writer.PropertyName("view");
            writer.Write(m_MapView == MapViewBack ? (Panorama != null && Panorama.DrawnView(areaKey) == BackSideKeeper.ViewBack ? MapViewBack : MapViewPanorama) : m_MapView);
            writer.PropertyName("pano");
            writer.Write(panoShown != null ? panoShown.Url : "");
            writer.PropertyName("panoState");
            writer.Write(PanoramaStateOf(ready));
            writer.PropertyName("panoAzDeg");   // the compass
            writer.Write(Fin(panoShown != null ? panoShown.ShownAzDeg : 0f));
            writer.PropertyName("panoBack");   // this area's last Panorama build found a back side (the Back side chip shows)
            writer.Write(ready && m_MapSize > 0f && Panorama != null && Panorama.HasBackSide(areaKey));
            writer.PropertyName("summitM");   // the area's summit, the hub's Mountain value (one definition, meters, -1 = none)
            writer.Write(ready && !float.IsNaN(m_MapTopM) ? Fin(m_MapTopM) : -1f);
            writer.PropertyName("baseM");
            writer.Write(ready && !float.IsNaN(m_MapBaseM) ? Fin(m_MapBaseM) : -1f);   // the base area (not the lowest trail point)
            writer.PropertyName("panoLines");
            WritePanoLines(writer, panoShown);
            writer.PropertyName("panoSpots");
            WritePanoSpots(writer, panoShown);
            // Options "Trail numbers" (the Plan and panorama labels put the number before the name while it is on)
            writer.PropertyName("numbersOn");
            writer.Write(Mod.Settings == null || Mod.Settings.ShowTrailNumbers);
            // the places rows (Plan: the box's map units; panel: the shown build's visible rows) and the parking totals
            writer.PropertyName("places");
            WritePlaceRows(writer, ready ? m_MapPlaceRows : null);
            writer.PropertyName("panoPlaces");
            WritePlaceRows(writer, panoShown != null ? PanoPlaceRows(panoShown) : null);
            writer.PropertyName("lotSpaces");
            writer.Write(ready ? m_MapLotSpaces : 0);
            writer.PropertyName("streetSpaces");
            writer.Write(ready ? m_MapStreetSpaces : 0);
            // the last Save as picture of this load (SkiResortHubUISystem.TrailMapExport.cs)
            PanoramaSystem panoExport = Panorama;
            writer.PropertyName("exportState");
            writer.Write(panoExport != null ? panoExport.ExportStatus : PanoramaSystem.ExportIdle);
            writer.PropertyName("exportFile");
            writer.Write(panoExport != null ? panoExport.ExportFile ?? "" : "");
            writer.PropertyName("exportFail");
            writer.Write(panoExport != null ? panoExport.ExportFail : 0);
            writer.PropertyName("trails");
            int nt = ready ? m_MapTrails.Count : 0;
            writer.ArrayBegin((uint)nt);
            for (int i = 0; i < nt; i++)
            {
                MapTrail t = m_MapTrails[i];
                writer.TypeBegin("SkiResortMod.TrailMapTrail");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, t.Entity);
                writer.PropertyName("name");
                writer.Write(t.Name ?? "");
                writer.PropertyName("band");
                writer.Write(t.Band);
                writer.PropertyName("gradePct");
                writer.Write(Fin(t.GradePct));
                writer.PropertyName("kind");
                writer.Write(t.Kind);
                writer.PropertyName("trailKind");
                writer.Write(t.TrailKind);
                writer.PropertyName("number");   // the saved piste number, 0 = none (always, whatever the Options switch says)
                writer.Write(t.Number);
                writer.PropertyName("defaultName");   // the name is the fallback "Trail N" that already holds the number (no label prefix)
                writer.Write(t.DefaultName);
                writer.PropertyName("openState");
                writer.Write(t.OpenState);
                writer.PropertyName("loop");
                writer.Write(t.Loop);
                writer.PropertyName("widthM");
                writer.Write(Fin(t.WidthM));
                writer.PropertyName("pts");
                WriteInts(writer, t.Pts);
                writer.PropertyName("thin");
                WriteInts(writer, t.Thin);
                writer.PropertyName("icy");
                WriteInts(writer, t.Icy);
                writer.PropertyName("park");   // the terrain park size, 0 none, 1-3 = S / M / L (the orange oval badge)
                writer.Write(t.ParkSize);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("lifts");
            int nl = ready ? m_MapLifts.Count : 0;
            writer.ArrayBegin((uint)nl);
            for (int i = 0; i < nl; i++)
            {
                MapLift l = m_MapLifts[i];
                writer.TypeBegin("SkiResortMod.TrailMapLift");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, l.Entity);
                writer.PropertyName("top");
                UnityWriters.Write(writer, l.Top);
                writer.PropertyName("name");
                writer.Write(l.Name ?? "");
                writer.PropertyName("x0");
                writer.Write(l.Pts.x);
                writer.PropertyName("y0");
                writer.Write(l.Pts.y);
                writer.PropertyName("x1");
                writer.Write(l.Pts.z);
                writer.PropertyName("y1");
                writer.Write(l.Pts.w);
                writer.PropertyName("status");
                writer.Write(l.Status);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("spots");
            int ns = ready ? m_MapSpots.Count : 0;
            writer.ArrayBegin((uint)ns);
            for (int i = 0; i < ns; i++)
            {
                MapSpot p = m_MapSpots[i];
                writer.TypeBegin("SkiResortMod.TrailMapSpot");
                writer.PropertyName("x");
                writer.Write(p.Pts.x);
                writer.PropertyName("y");
                writer.Write(p.Pts.y);
                writer.PropertyName("m");
                writer.Write(Fin(p.Kind == SpotLiftTop ? math.round(p.M) : p.M));   // lift tops: whole meters; the area summit and base are the hub value itself
                writer.PropertyName("kind");
                writer.Write(p.Kind);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("more");
            writer.Write(ready ? m_MapMore : 0);
            writer.PropertyName("bases");
            int nb = ready ? m_MapBases.Count : 0;
            writer.ArrayBegin((uint)nb);
            for (int i = 0; i < nb; i++)
            {
                MapBase b = m_MapBases[i];
                writer.TypeBegin("SkiResortMod.TrailMapBase");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, b.Entity);
                writer.PropertyName("name");
                writer.Write(b.Name ?? "");
                writer.PropertyName("lines");
                writer.ArrayBegin((uint)b.Lines.Count);
                foreach (List<int> line in b.Lines)
                    WriteInts(writer, line);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.TypeEnd();
        }

        /// <summary>The panorama of the shown map, or null (not ready, no box, the Plan view, or no build shown yet).</summary>
        private PanoramaSystem ShownPanorama(bool ready)
        {
            PanoramaSystem pano = ready && m_MapSize > 0f ? Panorama : null;
            return m_MapView != MapViewPlan && pano != null && pano.Url.Length > 0 ? pano : null;
        }

        /// <summary>TrailMapState.panoState: the panorama's state in the Panorama view, Failed in either view (the button is
        /// disabled then), Off otherwise.</summary>
        private int PanoramaStateOf(bool ready)
        {
            PanoramaSystem pano = ready && m_MapSize > 0f ? Panorama : null;
            if (pano == null)
                return PanoramaSystem.StateOff;
            return m_MapView != MapViewPlan || pano.State == PanoramaSystem.StateFailed ? pano.State : PanoramaSystem.StateOff;
        }

        /// <summary>TrailMapState.panoLines (the shown build's overlay; empty without one). A road line (kind 2) carries
        /// the road's name and its kind as the band (PanoramaRoads.Kind*); a building box (kind 3) no name; both no entity.</summary>
        private static void WritePanoLines(IJsonWriter writer, PanoramaSystem pano)
        {
            float[] lines = pano?.ShownLines;
            int nLines = 0;
            for (int at = 0; lines != null && at + 2 < lines.Length; at += 3 + 3 * (int)lines[at + 2])
                nLines++;
            writer.ArrayBegin((uint)nLines);
            for (int at = 0; lines != null && at + 2 < lines.Length; at += 3 + 3 * (int)lines[at + 2])
            {
                int kind = (int)lines[at], index = (int)lines[at + 1], count = (int)lines[at + 2];
                bool lift = kind == PanoramaPasses.LineLift, road = kind == PanoramaPasses.LineRoad, other = road || kind == PanoramaPasses.LineBox;
                writer.TypeBegin("SkiResortMod.TrailMapPanoLine");
                writer.PropertyName("kind");
                writer.Write(kind);
                writer.PropertyName("index");
                writer.Write(index);
                writer.PropertyName("name");
                writer.Write(road ? pano.RoadName(index) : other ? "" : lift ? pano.LiftName(index) : pano.TrailName(index));
                writer.PropertyName("band");
                writer.Write(road ? PanoramaRoads.LineKind(index) : other || lift ? 0 : pano.TrailBand(index));
                writer.PropertyName("number");   // the saved piste number of a trail line, 0 = none
                writer.Write(other || lift ? 0 : TrailNumberSystem.Current?.ShownNumberOf(pano.TrailEntity(index)) ?? 0);
                writer.PropertyName("entity");
                UnityWriters.Write(writer, other ? Entity.Null : lift ? pano.LiftEntity(index) : pano.TrailEntity(index));
                writer.PropertyName("pts");
                writer.ArrayBegin((uint)(count * 3));
                for (int k = 0; k < count * 3; k++)
                    writer.Write((int)lines[at + 3 + k]);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        /// <summary>TrailMapState.panoSpots (the shown build's summit and base; empty without one).</summary>
        private static void WritePanoSpots(IJsonWriter writer, PanoramaSystem pano)
        {
            float[] spots = pano?.ShownSpots;
            int nSpots = spots != null ? spots.Length / 5 : 0;
            writer.ArrayBegin((uint)nSpots);
            for (int i = 0; i < nSpots; i++)
            {
                writer.TypeBegin("SkiResortMod.TrailMapPanoSpot");
                writer.PropertyName("kind");
                writer.Write((int)spots[i * 5]);
                writer.PropertyName("x");
                writer.Write((int)spots[i * 5 + 1]);
                writer.PropertyName("y");
                writer.Write((int)spots[i * 5 + 2]);
                writer.PropertyName("m");
                writer.Write((int)spots[i * 5 + 3]);
                writer.PropertyName("visible");
                writer.Write(spots[i * 5 + 4] > 0.5f);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        private static void WriteInts(IJsonWriter writer, List<int> values)
        {
            writer.ArrayBegin((uint)values.Count);
            for (int i = 0; i < values.Count; i++)
                writer.Write(values[i]);
            writer.ArrayEnd();
        }
    }
}
