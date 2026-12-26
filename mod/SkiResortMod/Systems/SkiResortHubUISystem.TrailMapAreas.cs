// SkiResortHubUISystem.TrailMapAreas.cs - the painted trail map's part of the hub: what PanoramaSystem paints (trails, lifts, bases, heights, places
// and texts of the shown ski area), the areas of the map as buttons, the printed names as click boxes, and the player's area changes.
// Binding fields (TrailMapState): panoArea (on screen), panoWanted (asked for), panoBusy, panoAreas, panoNames, panoMask (the pictograms drawn),
// panoCanEdit, panoStyle; TrailMapLift.area, .areaTop. Triggers: trailMapArea, the trailMapArea* changes and trailMapStyle.
// The changes are saved with the city on the Welcome Sign (SkiMapArea.cs, SkiSetting.MapStyle); the only writes of the trail map.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>The lifts' base and top station heights (m), as m_MapLiftEnds.</summary>
        private readonly List<float2> m_MapLiftHeights = new List<float2>();
        /// <summary>Each lift's index in the areas' lists (PanoramaAreaMap.LiftBase), by its key.</summary>
        private readonly Dictionary<long, int> m_AreaLiftAt = new Dictionary<long, int>();

        // ---- what is painted -------------------------------------------------------------------------------------------------------------

        /// <summary>The shown ski area into a request of the painted map (BeginInput ... SetTexts).</summary>
        private void PushArea(PanoramaSystem pano)
        {
            bool eu = DisplayState.Scheme == GradeScheme.European, imperial = DisplayState.LengthImperial;
            Entity area = m_SelectedResort;
            pano.BeginInput();
            for (int t = 0; t < m_MapTrails.Count; t++)
            {
                MapTrail mt = m_MapTrails[t];
                TrailMarkAndInk(mt, eu, out int shape, out float3 color, out int ink);
                pano.AddTrail(m_MapGeom[t], mt.Loop, mt.TrailKind, mt.Band, mt.WidthM, mt.Name, mt.Entity, ink, shape, color, math.max(0, mt.Number));
            }
            for (int i = 0; i < m_MapLifts.Count; i++)
                pano.AddLift(m_MapLiftEnds[i].xy, m_MapLiftEnds[i].zw, m_MapLifts[i].Name, m_MapLifts[i].Entity);
            ResortBases bases = m_BaseAreas?.Of(area);
            for (int i = 0; bases != null && i < bases.Bases.Count; i++)
            {
                BaseGroup g = bases.Bases[i];
                string name = SkiBaseAreaSystem.NameOf(g);
                if (name.Length > 0)
                    pano.AddBase(name, g.Center.xz, BaseHeight(bases, g), g.Name == BaseName.Main, bases.Anchors[i]);
            }
            PushAreaPoints(pano);
            PushPlaces(pano);
            pano.SetTexts(area, AreaName(area), Hub("TRAIL_MAP", "Trail map"), SeasonLine(), StarsOnMap(area), Hub("TRAIL_MAP_NORTH", "N"), m => DisplayUnits.HeightText(m, imperial));
        }

        /// <summary>The height a base is marked with: its lowest lift bottom, else its highest lift top, else its ground.</summary>
        private float BaseHeight(ResortBases bases, BaseGroup g)
        {
            float low = float.PositiveInfinity;
            foreach (int m in g.Members)
                for (int i = 0; i < m_MapLiftEnds.Count; i++)
                    if (math.distancesq(bases.MemberXz[m], m_MapLiftEnds[i].xy) < 1f)
                        low = math.min(low, m_MapLiftHeights[i].x);
            return math.isfinite(low) ? low : math.isfinite(g.TopM) ? g.TopM : g.Center.y;
        }

        /// <summary>The season from the game's calendar ("Winter 2026/27"), "" without one.</summary>
        private int StarsOnMap(Entity area) => (m_StarSystem ??= World.GetOrCreateSystemManaged<ResortStarSystem>()).StarsOf(area);

        private string SeasonLine()
        {
            if (m_Time == null || m_ClimateSystem == null || m_PrefabSystem == null)
                return "";
            SkiClimateCalendar.WinterWindow(m_ClimateSystem, m_PrefabSystem, out float winterStart, out float winterEnd);
            int firstMonth = SkiMoneyRules.SeasonFirstMonthOf(winterStart);
            int seasonKey = SkiMoneyRules.SeasonKeyOfDate(m_Time.year, m_Time.normalizedDate, firstMonth);
            return PosterRules.SeasonText(Hub("TRAIL_MAP_EXPORT_FMT[Season]", "Winter {YEARS}"), seasonKey, firstMonth, winterStart, winterEnd);
        }

        // ---- the areas' names --------------------------------------------------------------------------------------------------------------

        /// <summary>An area's name, the player's or the automatic one. The words are read here, so the result may be called on a paint thread.</summary>
        private static Func<PanoramaAreaMap.Area, string> AreaTexts()
        {
            // literal keys: check-bundle R4 finds each one. Order: PartName
            var words = new[]
            {
                Loc("SkiResort.Hub.TRAIL_MAP_AREA[Main]", "Main base"), Loc("SkiResort.Hub.TRAIL_MAP_AREA[Upper]", "Upper mountain"), Loc("SkiResort.Hub.TRAIL_MAP_AREA[Summit]", "Summit"),
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[0]", "North side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[1]", "Northeast side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[2]", "East side"),
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[3]", "Southeast side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[4]", "South side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[5]", "Southwest side"),
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[6]", "West side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[7]", "Northwest side"),
            };
            string empty = Loc("SkiResort.Hub.TRAIL_MAP_AREA[Empty]", "Area {N}"), numbered = Loc("SkiResort.Label.BASE_AREA_NUMBERED", "{NAME} {N}");
            return a =>
            {
                string n = a.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(a.Name))
                    return a.Name;
                if (a.Auto == PartName.Empty)
                    return empty.Replace("{N}", n);
                string word = words[math.clamp((int)a.Auto, 0, words.Length - 1)];
                return a.Number > 1 ? numbered.Replace("{NAME}", word).Replace("{N}", n) : word;
            };
        }

        // ---- the player's changes ----------------------------------------------------------------------------------------------------------

        private void OnTrailMapArea(int area) => Trigger("trailMapArea", new Request { Kind = RequestKind.TrailMapArea, Int = area });

        private void OnTrailMapAreaName(int area, string name) => Trigger("trailMapAreaName", new Request { Kind = RequestKind.TrailMapAreaName, Int = area, Text = name });

        private void OnTrailMapAreaPoster(int area, bool on) => Trigger("trailMapAreaPoster", new Request { Kind = RequestKind.TrailMapAreaPoster, Int = area, Bool = on });

        private void OnTrailMapAreaTurn(int area, bool right) => Trigger("trailMapAreaTurn", new Request { Kind = RequestKind.TrailMapAreaTurn, Int = area, Bool = right });

        private void OnTrailMapAreaLift(Entity lift, int area) => Trigger("trailMapAreaLift", new Request { Kind = RequestKind.TrailMapAreaLift, Entity = lift, Int = area });

        private void OnTrailMapAreaReset() => Trigger("trailMapAreaReset", new Request { Kind = RequestKind.TrailMapAreaReset });

        /// <summary>Shows an area's picture (0 = the whole mountain) in the painted view.</summary>
        private void ApplyTrailMapArea(int area, string source)
        {
            PanoramaSystem pano = Panorama;
            if (pano == null || area != PanoramaSystem.WholeId && (pano.Areas == null || pano.Areas.PictureOf(area) < 0))
            {
                LastTriggerText = $"trailMapArea({area}): no such area";
                return;
            }
            pano.ShowArea(area);
            if (m_MapView != MapViewPanorama)
                ApplyTrailMapView(MapViewPanorama, source);
            LastTriggerText = $"trailMapArea({area})";
            m_TrailMapBinding?.Update();
        }

        private void ApplyTrailMapAreaEdit(in Request r, string source)
        {
            PanoramaSystem pano = Panorama;
            int area = r.Int;
            switch (r.Kind)
            {
                case RequestKind.TrailMapAreaName:
                    string name = r.Text;
                    EditAreas($"area {area} name '{name}'", (e, lifts, parts) => e.Rename(lifts, parts, area, name), source);
                    return;
                case RequestKind.TrailMapAreaPoster:
                    bool on = r.Bool;
                    EditAreas($"area {area} on the poster {(on ? "on" : "off")}", (e, lifts, parts) => e.SetPicture(lifts, parts, area, on), source);
                    return;
                case RequestKind.TrailMapAreaTurn:
                    int step = r.Bool ? 1 : -1, now = pano != null ? pano.ViewOf(area) : -1;
                    EditAreas($"area {area} view {(r.Bool ? "right" : "left")}", (e, lifts, parts) => now >= 0 && e.Turn(lifts, parts, area, now, step), source);
                    return;
                case RequestKind.TrailMapAreaLift:
                    long lift = MapAreaRows.KeyOf(r.Entity);
                    EditAreas($"lift {SkiLog.Ent(r.Entity)} to area {area}", (e, lifts, parts) => e.Move(lifts, parts, lift, area), source);
                    return;
                case RequestKind.TrailMapAreaReset:
                    EditAreas("reset", (e, lifts, parts) => { e.Reset(); return true; }, source);
                    return;
            }
        }

        private void OnTrailMapStyle(int style) => Trigger("trailMapStyle", new Request { Kind = RequestKind.TrailMapStyle, Int = style });

        /// <summary>The art style of the shown ski area's map, as saved (AreaEditsOf).</summary>
        private int m_MapStyle;

        /// <summary>Paints the shown ski area's map in another art style (PanoramaStyle) from now on.</summary>
        private void ApplyTrailMapStyle(int style, string source)
        {
            Entity sign = m_SelectedResort;
            bool done = style >= 0 && style < PanoramaStyle.Count && EntityManager.LiveObject(sign) && !EntityManager.HasComponent<Temp>(sign);
            if (done)
            {
                if (style != PanoramaStyle.Classic)
                    EntityManager.SetSetting(sign, SkiSetting.MapStyle, style);
                else
                    EntityManager.DropSetting(sign, SkiSetting.MapStyle);
                Panorama?.SetEdits(AreaEditsOf(sign));
            }
            LastTriggerText = $"trailMapStyle({style}){(done ? "" : ": refused")}";
            Mod.Log.Info($"Hub [trail map] style {style}{(done ? "" : ": refused")} ({source})");
            m_TrailMapBinding?.Update();
        }

        /// <summary>One change: the saved rows, changed against the lifts there are now, written back and shown. Refused while the areas of a changed
        /// resort are not known yet (its map is being painted).</summary>
        private void EditAreas(string what, Func<PanoramaAreaEdits, List<PanoramaAreaEdits.LiftNow>, int, bool> change, string source)
        {
            Entity sign = m_SelectedResort;
            PanoramaSplit split = Panorama?.CurrentSplit;
            bool done = false;
            if (split != null && EntityManager.LiveObject(sign) && !EntityManager.HasComponent<Temp>(sign))
            {
                PanoramaAreaEdits edits = AreaEditsOf(sign);
                done = change(edits, PanoramaAreaMap.LiftsOf(split), split.Parts);
                if (done)
                {
                    WriteAreaEdits(sign, edits);
                    Panorama.SetEdits(edits);
                }
            }
            string text = $"trail map areas: {what}{(done ? "" : split == null ? ": refused, the map is being painted" : ": refused")}";
            Mod.Log.Info($"Hub [trail map] {text} ({source})");
            LastTriggerText = text;
            m_TrailMapBinding?.Update();
        }

        private readonly List<SkiMapArea> m_AreaRows = new List<SkiMapArea>(), m_AreaRowsNew = new List<SkiMapArea>();
        private readonly List<SkiMapLift> m_AreaLifts = new List<SkiMapLift>(), m_AreaLiftsNew = new List<SkiMapLift>();

        /// <summary>The saved changes of a ski area (none without its Welcome Sign or its buffers).</summary>
        private PanoramaAreaEdits AreaEditsOf(Entity sign)
        {
            m_AreaRows.Clear();
            m_AreaLifts.Clear();
            if (sign != Entity.Null && EntityManager.HasBuffer<SkiMapArea>(sign))
                foreach (SkiMapArea a in EntityManager.GetBuffer<SkiMapArea>(sign, isReadOnly: true))
                    m_AreaRows.Add(a);
            if (sign != Entity.Null && EntityManager.HasBuffer<SkiMapLift>(sign))
                foreach (SkiMapLift l in EntityManager.GetBuffer<SkiMapLift>(sign, isReadOnly: true))
                    m_AreaLifts.Add(l);
            PanoramaAreaEdits edits = MapAreaRows.Read(m_AreaRows, m_AreaLifts);
            edits.Style = m_MapStyle = EntityManager.TryGetSetting(sign, SkiSetting.MapStyle, out int style) ? style : PanoramaStyle.Classic;
            return edits;
        }

        /// <summary>Writes the rows AreaEditsOf read last with their changes (MapAreaRows.Write keeps what an old row holds beside them); no change
        /// left = no buffers.</summary>
        private void WriteAreaEdits(Entity sign, PanoramaAreaEdits edits)
        {
            if (!edits.Any)
            {
                EntityManager.RemoveComponent<SkiMapArea>(sign);
                EntityManager.RemoveComponent<SkiMapLift>(sign);
                return;
            }
            MapAreaRows.Write(edits, m_AreaRows, m_AreaLifts, m_AreaRowsNew, m_AreaLiftsNew);
            DynamicBuffer<SkiMapArea> areas = EntityManager.HasBuffer<SkiMapArea>(sign) ? EntityManager.GetBuffer<SkiMapArea>(sign) : EntityManager.AddBuffer<SkiMapArea>(sign);
            areas.Clear();
            foreach (SkiMapArea a in m_AreaRowsNew)
                areas.Add(a);
            DynamicBuffer<SkiMapLift> lifts = EntityManager.HasBuffer<SkiMapLift>(sign) ? EntityManager.GetBuffer<SkiMapLift>(sign) : EntityManager.AddBuffer<SkiMapLift>(sign);
            lifts.Clear();
            foreach (SkiMapLift l in m_AreaLiftsNew)
                lifts.Add(l);
        }

        // ---- the binding -------------------------------------------------------------------------------------------------------------------

        /// <summary>TrailMapState.panoAreas; no rows for a ski area painted as one mountain, unless the player made it one (the whole
        /// mountain's card can then undo that).</summary>
        private void WritePanoAreas(IJsonWriter writer, PanoramaSystem pano)
        {
            PanoramaAreaMap map = pano?.Areas;
            int n = map != null && (map.Shown > 1 || map.Edited) ? map.Areas.Count : 0;
            Func<PanoramaAreaMap.Area, string> text = n > 0 ? AreaTexts() : null;
            writer.ArrayBegin((uint)n);
            for (int i = 0; i < n; i++)
            {
                PanoramaAreaMap.Area a = map.Areas[i];
                writer.TypeBegin("SkiResortMod.TrailMapArea");
                writer.PropertyName("id");
                writer.Write(a.Id);
                writer.PropertyName("name");
                writer.Write(text(a) ?? "");
                writer.PropertyName("picture");   // it has a lift, so a picture and a button
                writer.Write(a.Ends > 0);
                writer.PropertyName("poster");
                writer.Write(!a.PictureOff);
                writer.PropertyName("view");
                writer.Write(pano.ViewOf(a.Id));
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            // the lifts' areas (WriteTrailMap's lift rows read them)
            m_AreaLiftAt.Clear();
            PanoramaSplit split = n > 0 ? pano.LastSplit : null;
            for (int l = 0; split != null && l < split.Lifts.Length && l < map.LiftBase.Length; l++)
                m_AreaLiftAt[split.Lifts[l]] = l;
        }

        /// <summary>TrailMapState.panoNames: the click boxes of the shown picture.</summary>
        private static void WritePanoNames(IJsonWriter writer, PanoramaSystem shown)
        {
            IReadOnlyList<PanoramaSystem.NameBox> names = shown?.ShownNames;
            int nn = names?.Count ?? 0;
            writer.ArrayBegin((uint)nn);
            for (int i = 0; i < nn; i++)
            {
                PanoramaSystem.NameBox b = names[i];
                writer.TypeBegin("SkiResortMod.TrailMapPanoName");
                writer.PropertyName("kind");
                writer.Write(b.Kind);
                writer.PropertyName("entity");
                UnityWriters.Write(writer, b.Entity);
                writer.PropertyName("name");
                writer.Write(b.Name ?? "");
                writer.PropertyName("number");   // the picture has only the trail's number: the tooltip says the name
                writer.Write(b.Number);
                writer.PropertyName("x");
                writer.Write(Fin(b.Center.x));
                writer.PropertyName("y");
                writer.Write(Fin(b.Center.y));
                writer.PropertyName("w");
                writer.Write(Fin(2f * b.Half.x));
                writer.PropertyName("h");
                writer.Write(Fin(2f * b.Half.y));
                writer.PropertyName("angle");
                writer.Write(Fin(b.AngleDeg));
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        /// <summary>The areas of a lift's bottom and top station (0 = the resort has none).</summary>
        private int2 AreasOf(Entity lift)
        {
            PanoramaAreaMap map = Panorama?.Areas;
            return map != null && m_AreaLiftAt.TryGetValue(MapAreaRows.KeyOf(lift), out int l) ? new int2(map.Areas[map.LiftBase[l]].Id, map.Areas[map.LiftTop[l]].Id) : int2.zero;
        }
    }
}
