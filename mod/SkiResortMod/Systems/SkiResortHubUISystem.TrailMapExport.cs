// SkiResortHubUISystem.TrailMapExport.cs - the trail map's "Save as picture" (1.1 T346, contract 81, docs research 1.1 T346-REPORT).
// Trigger trailMapExport(size, labels): size 0 Screen (the game window's size), 1 Poster (4096 x 2560 with the printed band); labels false =
// the clean painting only. The hub hands PanoramaSystem.Export the map's trails and lifts (the same input as the Panorama view) and an
// ExportOrder with every text in the player's language and units: the area's name, the file name template, the summit and base texts,
// each trail's mark (the grading in use), and the band's facts (the frame's stats as mountainFacts / mapFrame count them, the map key,
// the lift table). The painting and the file happen off the main frame (PanoramaSystem.Export.cs).
// Binding fields (TrailMapState, contract 81): exportState (bindings.ts TRAIL_MAP_EXPORT), exportFile (the saved file's name), exportFail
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
                || m_MapLiftEnds.Count != m_MapLifts.Count || (m_MapTrails.Count == 0 && m_MapLifts.Count == 0))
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
            bool eu = DisplayState.Scheme == GradeScheme.European;
            pano.BeginInput();
            for (int t = 0; t < m_MapTrails.Count; t++)
            {
                MapTrail mt = m_MapTrails[t];
                TrailMarkAndInk(mt, eu, out _, out _, out int ink);
                pano.AddTrail(m_MapGeom[t], mt.Loop, mt.TrailKind, mt.Band, mt.WidthM, mt.Name, mt.Entity, ink);
            }
            for (int i = 0; i < m_MapLifts.Count; i++)
                pano.AddLift(m_MapLiftEnds[i].xy, m_MapLiftEnds[i].zw, m_MapLifts[i].Name, m_MapLifts[i].Entity);
            PushAreaPoints(pano);   // r9: the hub's summit and base (one definition); T353a: the base area, the lowest-point mark and the peaks
            PushPlaces(pano);       // T353b: the area's places and parking totals (the poster's icon rows and key)
            bool started = pano.Export(m_MapMin, m_MapSize, order);
            Mod.Log.Info($"Hub [trail map] save as picture: {(size == ExportSizePoster ? "Poster" : "Screen")}, names {(labels ? "on" : "off")}, " +
                         $"{m_MapTrails.Count} trails, {m_MapLifts.Count} lifts ({source}){(started ? "" : ": not started")}");
            LastTriggerText = $"trailMapExport({size}, {labels}){(started ? "" : ": not started")}";
            m_TrailMapBinding?.Update();
        }

        /// <summary>T352c: a trail's label mark (shape, color) and its painted line's ink, from ONE class: the band and, in European grading,
        /// DisplayUnits.EuClassOf(band, crux grade). The panel and the picture both call it (FALCON-PLUNGE-DIAG section 1: the line kept the
        /// North American band colors while the mark followed the scheme). PanoramaBatch PB-ink checks the pair.</summary>
        private static void TrailMarkAndInk(MapTrail mt, bool eu, out int shape, out float3 color, out int ink)
        {
            int cls = (int)DisplayUnits.EuClassOf(mt.Band, mt.GradePct);
            shape = PosterRules.MarkShape(mt.Band, cls, eu);
            color = PosterRules.MarkColor(mt.Band, cls, eu);
            ink = PanoramaPasses.TrailInkOf(mt.Band, cls, eu);
        }

        /// <summary>The order: sizes, folders, texts, marks and the band's facts of the selected area.</summary>
        private void ExportOrderOf(int size, bool labels, out PanoramaSystem.ExportOrder order)
        {
            bool imperial = DisplayState.LengthImperial;
            bool eu = DisplayState.Scheme == GradeScheme.European;
            Entity area = m_SelectedResort;
            string root = Environment.GetEnvironmentVariable("CSII_USERDATAPATH");
            if (string.IsNullOrEmpty(root))
                root = UnityEngine.Application.persistentDataPath;   // main-thread ok: the trigger frame (SkiDiagnostics.LogFilePath's rule)
            string summitFmt = Hub("TRAIL_MAP_FMT[Summit]", "Summit {M}"), baseFmt = Hub("TRAIL_MAP_FMT[Base]", "Base {M}");
            order = new PanoramaSystem.ExportOrder
            {
                Choice = size == ExportSizePoster ? PosterRules.SizePoster : PosterRules.SizeScreen,
                Labels = labels,
                ScreenW = UnityEngine.Screen.width,
                ScreenH = UnityEngine.Screen.height,
                Area = AreaName(area),
                FallbackArea = Hub("TRAIL_MAP_EXPORT_AREA", "Ski area"),
                Title = Hub("TRAIL_MAP", "Trail map"),
                North = Hub("TRAIL_MAP_NORTH", "N"),
                FileTemplate = Hub("TRAIL_MAP_EXPORT_FILE", "{NAME} trail map {DATE}"),
                SummitText = m => summitFmt.Replace("{M}", DisplayUnits.HeightText(m, imperial)),
                BaseText = m => baseFmt.Replace("{M}", DisplayUnits.HeightText(m, imperial)),
                HeightText = m => DisplayUnits.HeightText(m, imperial),
                FontFolder = Path.Combine(UnityEngine.Application.dataPath, PosterRules.FontSubFolder),
                OutFolder = Path.Combine(root, "Screenshots"),
            };
            bool numbersOn = Mod.Settings == null || Mod.Settings.ShowTrailNumbers;
            foreach (MapTrail mt in m_MapTrails)
            {
                TrailMarkAndInk(mt, eu, out int shape, out float3 c, out _);
                order.Marks.Add(new float4(shape, c));
                // T352f steps 4 and 5: the panel's rule (trailMapRules numberedMap / panoDiscNumber): a saved number while Options "Trail
                // numbers" is on, unless the fallback name ("Trail 12") already holds it
                order.Numbers.Add(numbersOn && labels && mt.Number >= 1 && !mt.DefaultName && !string.IsNullOrEmpty(mt.Name) ? mt.Number : 0);
            }
            // T352f step 3: the inset's heading by side (literal keys: check-bundle R4 finds each one)
            order.SideNames = new[]
            {
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[0]", "North side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[1]", "Northeast side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[2]", "East side"),
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[3]", "Southeast side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[4]", "South side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[5]", "Southwest side"),
                Loc("SkiResort.Hub.TRAIL_MAP_SIDE[6]", "West side"), Loc("SkiResort.Hub.TRAIL_MAP_SIDE[7]", "Northwest side"),
            };
            if (size == ExportSizePoster && labels)
                order.Facts = FactsOf(area, imperial, eu);
        }

        /// <summary>T353c: what the poster's key says of the places: the glyph mask (bit = Pictos id) and the lot and street spaces. From
        /// T353b's places of this map (BuildPlaces: the same world records PushPlaces gives the painting), so the key names only the kinds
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
        private PosterRules.Facts FactsOf(Entity area, bool imperial, bool eu)
        {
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
            // T352e: the season line from the game's calendar, read here on the trigger frame (main thread, once per request)
            if (m_Time != null && m_ClimateSystem != null && m_PrefabSystem != null)
            {
                SkiClimateCalendar.WinterWindow(m_ClimateSystem, m_PrefabSystem, out float winterStart, out float winterEnd);
                int firstMonth = SkiMoneyRules.SeasonFirstMonthOf(winterStart);
                int seasonKey = SkiMoneyRules.SeasonKeyOfDate(m_Time.year, m_Time.normalizedDate, firstMonth);
                f.Season = PosterRules.SeasonText(Hub("TRAIL_MAP_EXPORT_FMT[Season]", "Winter {YEARS}"), seasonKey, firstMonth, winterStart, winterEnd);
            }
            string moreFmt = Hub("TRAIL_MAP_EXPORT_FMT[MoreLifts]", "{N} more lifts");
            f.MoreLifts = n => moreFmt.Replace("{N}", n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture));
            // the trails and lifts of the area (mountainFacts: the longest, the lit trails and the snowmaking share are the pistes'; the
            // Trails and Lifts cells are the hub's totals, r9 slot3-map: every trail the hub counts, cat tracks too, and every lift row)
            int pistes = 0, lit = 0;
            float longest = -1f, areaM2 = 0f, gunM2 = 0f;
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
                longest = math.max(longest, r.LengthM);
            }
            bool hasRow = false;
            ResortStats row = default;
            int liftsComplete = -1;
            for (int i = 0; i < m_Stats.ResortCount; i++)
                if (m_Stats.GetResort(i).Sign == area)
                {
                    row = m_Stats.GetResort(i);
                    hasRow = true;
                    liftsComplete = i < m_Stats.ResortLiveCount ? m_Stats.GetResortLive(i).LiftsComplete : -1;
                    break;
                }
            // the hub's totals (hubRules.liftsTile: drawn = the larger of the census rows and the complete lifts)
            int trailsTotal = hasRow ? row.Runs : pistes;
            int liftsTotal = hasRow ? math.max(row.LiftRows, math.max(0, liftsComplete)) : 0;
            const string dash = "–";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string[] values =
            {
                !float.IsNaN(m_MapTopM) ? DisplayUnits.HeightText(m_MapTopM, imperial) : dash,
                !float.IsNaN(m_MapBaseM) ? DisplayUnits.HeightText(m_MapBaseM, imperial) : dash,   // T353a: the base area
                hasRow && row.VerticalM >= 0f ? DisplayUnits.HeightText(row.VerticalM, imperial) : dash,   // the hub's Vertical drop itself
                longest >= 0f ? DisplayUnits.LengthText(longest, imperial) : dash,
                trailsTotal.ToString("#,0", inv),
                liftsTotal.ToString("#,0", inv),
                hasRow && row.CapacityPerHour >= 0f ? Hub("TRAIL_MAP_FMT[Capacity]", "{CAP}/h").Replace("{CAP}", math.round(row.CapacityPerHour).ToString("#,0", inv)) : dash,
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
                if (eu)
                {
                    int green = math.min(math.max(0, row.Green), math.max(0, row.EuGreen));
                    counts = new[] { row.Flat, green, row.Green - green, row.Blue, row.Black, row.DoubleBlack };
                    colors = new[] { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Red, PosterRules.Black, PosterRules.Route };
                }
                else
                {
                    counts = new[] { row.Flat, row.Green, row.Blue, row.Black, row.DoubleBlack };
                    colors = new[] { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Black, PosterRules.DoubleBlack };   // r10: double black has its own look (PosterRules.ShareBar)
                }
                for (int k = 0; k < counts.Length; k++)
                    if (counts[k] > 0)
                    {
                        f.ShareCounts.Add(counts[k]);
                        f.ShareColors.Add(colors[k]);
                    }
            }
            // the map key: the grading in use (the hub legend's rows)
            if (eu)
            {
                string[] keys = { "Green", "Blue", "Red", "Black", "Route" };
                string[] words = { "green", "blue", "red", "black", "ski route" };
                // r12 (test slot 7 idea): only the classes the area's trails have, as the pictogram key (units.ts euCounts); none known: all five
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
                // r13 batch 4: only the bands the area's trails have, as the European key (PosterRules.NaBandsShown); none rated: all four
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
            // T353c: the place glyphs' words (the key names only the glyphs in PictoMask) and the parking counts. PictoMask and the counts
            // come from T353b's places of this map (PlaceKeyFacts: the glyphs of the area's places known on this trigger frame, the lot and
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
                    // T352a: the hub's capacity (-1 = no chair rides or no power: a dash, HubRules.LiftCapacityShown)
                    Capacity = PosterRules.CapacityText(capFmt, found ? l.CapacityPerHour : -1f, inv, dash),
                });
            }
            return f;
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
