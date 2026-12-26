// SkiResortHubUISystem.TrailMapExport.cs - the trail map's "Save as picture".
// Trigger trailMapExport(size, labels): size 0 Screen (the game window's size), 1 Poster (4096 x 2560 with the printed band); labels false =
// the clean painting only. The hub hands PanoramaSystem.Export the map's trails and lifts (the same input as the Panorama view) and an
// ExportOrder with every text in the player's language and units: the area's name, the file name templates and the band's facts (the frame's
// stats as mountainFacts / mapFrame count them, the map key, the lift table, the trail table). The painting and the file happen off the main
// thread (PanoramaSystem.Export.cs).
// Binding fields (TrailMapState): exportState (bindings.ts TRAIL_MAP_EXPORT), exportFile (the saved file's name), exportList (the trail list's own file), exportFail
// (1 the Screenshots folder could not be written, 2 the picture could not be made). Never saved.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>bindings.ts TRAIL_MAP_EXPORT_SIZE.</summary>
        private const int ExportSizeScreen = 0, ExportSizePoster = 1;

        /// <summary>The lift stations of the map's lifts in world xz (base, top), kept from BuildMap for the export.</summary>
        private readonly List<float4> m_MapLiftEnds = new List<float4>();

        private int m_MapExportRevision = int.MinValue;

        private void OnTrailMapExport(int size, bool labels) =>
            Trigger("trailMapExport", new Request { Kind = RequestKind.TrailMapExport, Int = size, Bool = labels });

        private static string Loc(string key, string fallback)
        {
            var dictionary = Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary;
            return dictionary != null && dictionary.TryGetValue(key, out string text) && !string.IsNullOrEmpty(text) ? text : fallback;
        }

        private static string Hub(string key, string fallback) => Loc("SkiResort.Hub." + key, fallback);

        private void ApplyTrailMapExport(int size, bool labels, string source)
        {
            PanoramaSystem pano = Panorama;
            if (pano == null || !m_TrailMapOpen || !m_TrailMapReady || m_MapSize <= 0f || m_MapGeom.Count != m_MapTrails.Count
                || m_MapLiftEnds.Count != m_MapLifts.Count || m_MapArea != m_SelectedResort || (m_MapTrails.Count == 0 && m_MapLifts.Count == 0))
            {
                LastTriggerText = $"trailMapExport({size}, {labels}): no map to save";
                return;
            }
            if (pano.ExportBusyNow)
            {
                LastTriggerText = $"trailMapExport({size}, {labels}): one is being saved";
                return;
            }
            ExportOrderOf(size, labels, out PanoramaSystem.ExportOrder order);
            PushArea(pano);
            bool started = pano.Export(m_MapMin, m_MapSize, AreaEditsOf(m_SelectedResort), order);
            Mod.Log.Info($"Hub [trail map] save as picture: {(size == ExportSizePoster ? "Poster" : "Screen")}, names {(labels ? "on" : "off")}, " +
                         $"{m_MapTrails.Count} trails, {m_MapLifts.Count} lifts ({source}){(started ? "" : ": not started")}");
            LastTriggerText = $"trailMapExport({size}, {labels}){(started ? "" : ": not started")}";
            m_TrailMapBinding?.Update();
        }

        /// <summary>a trail's label mark (shape, color) and its painted line's ink, from ONE class: the band and, in European grading,
        /// DisplayUnits.EuClassOf(band, crux grade). The panel and the picture both call it (FALCON-PLUNGE-DIAG section 1: the line kept the
        /// North American band colors while the mark followed the scheme). PanoramaBatch PB-ink checks the pair.</summary>
        private static void TrailMarkAndInk(MapTrail mt, bool eu, out int shape, out float3 color, out int ink)
        {
            int cls = (int)DisplayUnits.EuClassOf(mt.Band, mt.GradePct);
            shape = PosterRules.MarkShape(mt.Band, cls, eu);
            color = PosterRules.MarkColor(mt.Band, cls, eu);
            ink = PanoramaPasses.TrailInkOf(mt.Band, cls, eu);
        }

        /// <summary>The order: sizes, folders, texts and the band's facts of the selected area.</summary>
        private void ExportOrderOf(int size, bool labels, out PanoramaSystem.ExportOrder order)
        {
            bool imperial = DisplayState.LengthImperial;
            bool eu = DisplayState.Scheme == GradeScheme.European;
            Entity area = m_SelectedResort;
            string root = Environment.GetEnvironmentVariable("CSII_USERDATAPATH");
            if (string.IsNullOrEmpty(root))
                root = UnityEngine.Application.persistentDataPath;   // main-thread ok: the trigger frame (SkiDiagnostics.LogFilePath's rule)
            order = new PanoramaSystem.ExportOrder
            {
                Choice = size == ExportSizePoster ? PosterRules.SizePoster : PosterRules.SizeScreen,
                Labels = labels,
                ScreenW = UnityEngine.Screen.width,
                ScreenH = UnityEngine.Screen.height,
                Area = AreaName(area),
                FallbackArea = Hub("TRAIL_MAP_EXPORT_AREA", "Ski area"),
                FileTemplate = Hub("TRAIL_MAP_EXPORT_FILE", "{NAME} trail map {DATE}"),
                ListTemplate = Hub("TRAIL_MAP_EXPORT_FILE_LIST", "{NAME} trail list {DATE}"),
                AreaText = AreaTexts(),
                OutFolder = Path.Combine(root, "Screenshots"),
            };
            if (size == ExportSizePoster && labels)
            {
                order.Facts = FactsOf(area, imperial, eu, out List<int> shapes);
                order.Trails = TrailTableOf(imperial, eu);
                order.Trails.ShareShapes.AddRange(shapes);
            }
        }

        /// <summary>what the poster's key says of the places: the glyph mask (bit = Pictos id) and the lot and street spaces. From
        /// the places of this map (BuildPlaces: the same world records PushPlaces gives the painting), so the key names only the kinds
        /// the area has: no restroom row without a restroom place, no parking line without lots.</summary>
        private void PlaceKeyFacts(out int mask, out int lotSpaces, out int streetSpaces)
        {
            var recs = new PlaceFloats { L = m_MapPlaceRecs };
            mask = Pictos.KeyMask(ref recs);
            lotSpaces = m_MapLotSpaces;
            streetSpaces = m_MapStreetSpaces;
        }

        /// <summary>The band's facts: the hub frame's stats (hubRules mountainFacts: pistes are the trails that are not cat tracks,
        /// snowmaking = the share of their area with guns, lit trails, lifts that run), the area row (ratings, capacity, lodges), the map
        /// key of the grading in use, and the lift table (the map's lifts, in the map's order).</summary>
        private PosterRules.Facts FactsOf(Entity area, bool imperial, bool eu, out List<int> shapes)
        {
            shapes = new List<int>();
            var f = new PosterRules.Facts
            {
                Area = AreaName(area),
                Title = Hub("TRAIL_MAP", "Trail map"),
                Safety = Hub("TRAIL_MAP_EXPORT_SAFETY", "Stay off closed trails."),
                North = Hub("TRAIL_MAP_NORTH", "N"),
                StatsTitle = Hub("TRAIL_MAP_EXPORT_HEAD[Stats]", "Mountain stats"),
                KeyTitle = Hub("TRAIL_MAP_EXPORT_HEAD[Key]", "Map key"),
                LiftsTitle = Hub("TRAIL_MAP_EXPORT_HEAD[Lifts]", "Lifts"),
                LiftWord = Hub("TRAIL_MAP_LEGEND[Lift]", "Lift"),
                HeadName = Hub("TRAIL_MAP_LEGEND[Lift]", "Lift"),
                HeadType = Hub("TRAIL_MAP_EXPORT_HEAD[Type]", "Type"),
                HeadLength = Hub("LIFT_LENGTH", "Length"),
                HeadRide = Hub("LIFT_RIDE", "Ride time"),
                HeadCapacity = Hub("LIFT_CAPACITY", "Capacity"),
            };
            f.Season = SeasonLine();
            f.Stars = StarsOnMap(area);
            string moreFmt = Hub("TRAIL_MAP_EXPORT_FMT[MoreLifts]", "{N} more lifts");
            f.MoreLifts = n => moreFmt.Replace("{N}", n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture));
            // the trails and lifts of the area (mountainFacts: the lit trails and the snowmaking share are the pistes'; the Trails and Lifts
            // cells are the hub's totals: every trail without the cat tracks, and every lift row)
            int pistes = 0, lit = 0;
            float areaM2 = 0f, gunM2 = 0f;
            for (int i = 0; i < m_Stats.RunCount; i++)
            {
                RunStats r = m_Stats.GetRun(i);
                if (r.Sign != area || RunFeatures.FromKind(r.Kind).IsCatTrack)   // the hub's mountainFacts skips cat tracks (RUN_KIND.CatTrack)
                    continue;
                pistes++;
                float a = r.AreaM2 > 0f ? r.AreaM2 : 0f;
                areaM2 += a;
                if (r.GunSpacingM > 0) gunM2 += a;
                if (r.LightSpacingM > 0) lit++;
            }
            bool hasRow = m_Stats.TryGetResort(area, out ResortStats row, out int ri);
            int liftsComplete = hasRow && ri < m_Stats.ResortLiveCount ? m_Stats.GetResortLive(ri).LiftsComplete : -1;
            // the hub's totals (hubRules.liftsTile: drawn = the larger of the census rows and the complete lifts)
            int trailsTotal = hasRow ? math.max(0, row.Runs - row.CatTracks) : pistes;
            int liftsTotal = hasRow ? math.max(row.LiftRows, math.max(0, liftsComplete)) : 0;
            const string dash = "–";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            float longest = PosterRules.LongestOf(m_MapTrailFacts);
            float vertical = PosterRules.VerticalOf(m_MapTopM, m_MapBaseM, imperial ? DisplayUnits.FeetPerMeter : 1f);
            string[] values =
            {
                !float.IsNaN(m_MapTopM) ? DisplayUnits.HeightText(m_MapTopM, imperial) : dash,
                !float.IsNaN(m_MapBaseM) ? DisplayUnits.HeightText(m_MapBaseM, imperial) : dash,   // the base area
                vertical >= 0f ? DisplayUnits.HeightText(vertical, imperial) : dash,   // summit - base, as the hub's frame
                longest >= 0f ? DisplayUnits.LengthText(longest, imperial) : dash,
                trailsTotal.ToString("#,0", inv),
                liftsTotal.ToString("#,0", inv),
                PosterRules.CapacityText(Hub("TRAIL_MAP_FMT[Capacity]", "{CAP}/h"), hasRow ? row.RatedPerHour : -1f, inv, dash),   // every lift, running or not
                areaM2 > 0f ? math.round(100f * gunM2 / areaM2).ToString("0", inv) + "%" : dash,
            };
            string[] labels =
            {
                Hub("TRAIL_MAP_STAT[Summit]", "Summit"), Hub("TRAIL_MAP_STAT[Base]", "Base"), Hub("TRAIL_MAP_STAT[Vertical]", "Vertical"),
                Hub("MOUNTAIN[Longest]", "Longest trail"), Hub("MOUNTAIN[Runs]", "Trails"), Hub("MOUNTAIN[Lifts]", "Lifts"),
                Hub("MOUNTAIN[Capacity]", "Uphill capacity"), Hub("MOUNTAIN[Snowmaking]", "Snowmaking"),
            };
            for (int i = 0; i < 8; i++)
            {
                f.StatValue[i] = values[i];
                f.StatLabel[i] = labels[i];
            }
            // the share bar: trails by rating (units.ts euCounts in European grading), the frame's colors
            if (hasRow)
            {
                int[] counts;
                float3[] colors;
                int[] marks;
                if (eu)
                {
                    int green = math.min(math.max(0, row.Green), math.max(0, row.EuGreen));
                    counts = new[] { row.Flat, green, row.Green - green, row.Blue, row.Black, row.DoubleBlack };
                    colors = new[] { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Red, PosterRules.Black, PosterRules.Route };
                    marks = new[] { PosterRules.MarkShape(0, 0, true), PosterRules.MarkShape(0, 1, true), PosterRules.MarkShape(0, 2, true), PosterRules.MarkShape(0, 3, true),
                        PosterRules.MarkShape(0, 4, true), PosterRules.MarkShape(0, 5, true) };
                }
                else
                {
                    counts = new[] { row.Flat, row.Green, row.Blue, row.Black, row.DoubleBlack };
                    colors = new[] { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Black, PosterRules.DoubleBlack };   // double black has its own look (PosterRules.ShareBar)
                    marks = new[] { PosterRules.MarkShape(0, 0, false), PosterRules.MarkShape(1, 0, false), PosterRules.MarkShape(2, 0, false), PosterRules.MarkShape(3, 0, false),
                        PosterRules.MarkShape(4, 0, false) };
                }
                for (int k = 0; k < counts.Length; k++)
                    if (counts[k] > 0)
                    {
                        f.ShareCounts.Add(counts[k]);
                        f.ShareColors.Add(colors[k]);
                        shapes.Add(marks[k]);
                    }
            }
            // the map key: the grading in use (the hub legend's rows)
            if (eu)
            {
                string[] keys = { "Green", "Blue", "Red", "Black", "Route" };
                string[] words = { "green", "blue", "red", "black", "ski route" };
                // only the classes the area's trails have, as the pictogram key (units.ts euCounts); none known: all five
                bool[] has = PosterRules.EuClassesShown(hasRow, row.Flat, row.Green, row.EuGreen, row.Blue, row.Black, row.DoubleBlack);
                for (int c = 1; c <= 5; c++)
                    if (has[c])
                        f.Key.Add(new PosterRules.KeyRow
                        {
                            Shape = PosterRules.MarkShape(0, c, true),
                            Color = PosterRules.MarkColor(0, c, true),
                            Word = Capitalized(Hub($"TRAIL_MAP_LEGEND[{keys[c - 1]}]", words[c - 1])),
                        });
            }
            else
            {
                string[] keys = { "Easy", "MoreDifficult", "MostDifficult", "Experts" };
                string[] words = { "Easy", "More difficult", "Most difficult", "Experts only" };
                // only the bands the area's trails have, as the European key (PosterRules.NaBandsShown); none rated: all four
                bool[] has = PosterRules.NaBandsShown(hasRow, row.Green, row.Blue, row.Black, row.DoubleBlack);
                for (int b = 1; b <= 4; b++)
                    if (has[b])
                        f.Key.Add(new PosterRules.KeyRow
                        {
                            Shape = PosterRules.MarkShape(b, 0, false),
                            Color = PosterRules.MarkColor(b, 0, false),
                            Word = Hub($"TRAIL_MAP_LEGEND[{keys[b - 1]}]", words[b - 1]),
                        });
            }
            // the services (mapFrame: only those there are)
            if (hasRow && row.Lodges > 0)
                f.Services.Add(Hub("TRAIL_MAP_FMT[Lodges]", "Lodges: {N}").Replace("{N}", row.Lodges.ToString("#,0", inv)));
            if (lit > 0)
                f.Services.Add(Hub("TRAIL_MAP_FMT[Lit]", "Lit trails: {N}").Replace("{N}", lit.ToString("#,0", inv)));
            // the place glyphs' words (the key names only the glyphs in PictoMask) and the parking counts. PictoMask and the counts
            // come from the places of this map (PlaceKeyFacts: the glyphs of the area's places known on this trigger frame, the lot and
            // street spaces).
            string[] placeKeys = { "Tickets", "Food", "School", "FirstAid", "Restroom", "Lodging", "Medical", "Bus", "Train", "Parking", "PaidParking" };
            string[] placeWords = { "Tickets", "Food", "Ski school", "First aid", "Restrooms", "Lodging", "Medical", "Bus", "Train", "Parking", "Paid parking" };
            for (int id = 0; id < Pictos.Count; id++)
                f.PictoWords[id] = Hub($"TRAIL_MAP_PLACE[{placeKeys[id]}]", placeWords[id]);
            PlaceKeyFacts(out f.PictoMask, out int lotSpaces, out int streetSpaces);
            if (lotSpaces > 0)
                f.Services.Add(Hub("TRAIL_MAP_FMT[ParkingLots]", "Parking: {N} spaces").Replace("{N}", lotSpaces.ToString("#,0", inv)));
            if (streetSpaces > 0)
                f.Services.Add(Hub("TRAIL_MAP_FMT[ParkingStreet]", "{N} on the street").Replace("{N}", streetSpaces.ToString("#,0", inv)));
            // the lift table: the map's lifts in the map's order
            string rideFmt = Hub("TRAIL_MAP_EXPORT_FMT[Ride]", "{M} min");
            string seatsFmt = Hub("TRAIL_MAP_EXPORT_FMT[Seats]", "{SEATS}-seat {TYPE}"), capFmt = Hub("TRAIL_MAP_FMT[Capacity]", "{CAP}/h");
            foreach (MapLift ml in m_MapLifts)
            {
                LiftStats l = default;
                bool found = false;
                for (int i = 0; i < m_Stats.LiftCount && !found; i++)
                    if (m_Stats.GetLift(i).Entity == ml.Entity)
                    {
                        l = m_Stats.GetLift(i);
                        found = true;
                    }
                f.Lifts.Add(new PosterRules.LiftRow
                {
                    Name = ml.Name ?? "",
                    Type = found && !string.IsNullOrEmpty(l.Type) ? PosterRules.TypeText(seatsFmt, Hub($"LIFT_TYPE[{l.Type}]", l.Type), l.Seats) : dash,
                    Length = found && l.LengthM > 0f ? DisplayUnits.LengthText(l.LengthM, imperial) : dash,
                    Ride = found && l.RideTimeS > 0f ? rideFmt.Replace("{M}", math.max(1f, math.round(l.RideTimeS / 60f)).ToString("0", inv)) : dash,
                    Capacity = PosterRules.CapacityText(capFmt, found ? l.RatedPerHour : -1f, inv, dash),   // rated: a print is read at any hour
                });
            }
            return f;
        }

        /// <summary>The trail table: every trail of the map with its saved number, its mark in the grading in use, its length and heights as the hub's
        /// trail rows have them.</summary>
        private PrintSheet.Facts TrailTableOf(bool imperial, bool eu)
        {
            var p = new PrintSheet.Facts
            {
                TrailsTitle = Hub("MOUNTAIN[Runs]", "Trails"),
                HeadTrail = Hub("TRAIL_MAP_EXPORT_HEAD[Trail]", "Trail"),
                HeadLength = Hub("LIFT_LENGTH", "Length"),
                HeadTop = Hub("TRAIL_MAP_EXPORT_HEAD[Top]", "Top"),
                HeadBottom = Hub("TRAIL_MAP_EXPORT_HEAD[Bottom]", "Bottom"),
                HeadDrop = Hub("TRAIL_MAP_EXPORT_HEAD[Drop]", "Drop"),
                OtherSheet = Hub("TRAIL_MAP_EXPORT_HEAD[OtherSheet]", "The trail list is a picture of its own."),
            };
            const string dash = "–";
            for (int i = 0; i < m_MapTrails.Count; i++)
            {
                MapTrail mt = m_MapTrails[i];
                float3 fact = m_MapTrailFacts[i];
                TrailMarkAndInk(mt, eu, out int shape, out float3 color, out _);
                bool known = !float.IsNaN(fact.x);
                p.Trails.Add(new PrintSheet.TrailRow
                {
                    Number = math.max(0, mt.Number),
                    Name = mt.Name ?? "",
                    Shape = shape,
                    Color = color,
                    Length = known ? DisplayUnits.LengthText(fact.x, imperial) : dash,
                    Top = known ? DisplayUnits.HeightText(fact.y, imperial) : dash,
                    Bottom = known ? DisplayUnits.HeightText(fact.z, imperial) : dash,
                    Drop = known ? DisplayUnits.HeightText(PrintSheet.Drop(fact.y, fact.z, imperial ? DisplayUnits.FeetPerMeter : 1f), imperial) : dash,
                });
            }
            PrintSheet.Sort(p.Trails);
            return p;
        }

        /// <summary>The first letter upper case (the European legend words are lower case in a sentence: "green").</summary>
        private static string Capitalized(string s) =>
            string.IsNullOrEmpty(s) ? "" : char.ToUpper(s[0], System.Globalization.CultureInfo.CurrentCulture) + s.Substring(1);

        /// <summary>PushTrailMap: the export's status changed (saving, saved, failed): push once.</summary>
        private bool TrailMapExportChanged()
        {
            PanoramaSystem pano = Panorama;
            if (pano == null || pano.ExportRevision == m_MapExportRevision)
                return false;
            m_MapExportRevision = pano.ExportRevision;
            return true;
        }
    }
}
