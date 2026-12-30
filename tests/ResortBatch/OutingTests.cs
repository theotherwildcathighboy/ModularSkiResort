// r69 (travel-scope R-b, lever L4): sightseeing tourists ski (SkiOutingRules, SkiOutingDay; the system side SkiRiderSystem.Outings.cs).
// - OT-1 HeadsTo and the load's adoption (save / reload: an outing rider comes back from its meeting; a claimed ski day wins)
// - OT-2 StayFrames: inside the stay band (the blue band of the stays by level), one draw per citizen and day (a reload the same day draws the same stay)
// - OT-3 Deadline: the stay, never past the closing; out of hours = now; wrapping frames
// - OT-4 the release never ends an outing's Leisure (the outing ends the vanilla way); no lunch for outings
// - OT-5 SoloSkip: the reasons in order
// - OT-6 the outing ends: the release watch (Finished) and its overdue test
// - OT-7 hour bands
// - OT-8 the day line (format, partial, reset)
// - OT-9 a day in steps: taken, saved and reloaded mid-day, released, the meeting attends and ends
// - OT-10 the ticket price at the lodge door (T258's gate rule reused: SkiDayRules.PartyWalksAway)
// - OT-SRC the option, its text, the lock line, the system's use of the rules (off = no outing taken)
// - OT-11 (r75) the re-take loop: a citizen taken (or adopted) today is never taken again that day
// - OT-12 (r75) revenue: a party counts at the lift intake (SkiOutingRules.PartyArrival), exactly once, adopted parties not again
// - OT-13 (r75) the release watch: inside the lodge, on a new trip or gone is finished, never overdue (SkiOutingRules.PlaceOf)
// - OT-R75SRC the wiring of OT-11..OT-13 and the once-per-load snapshot line
// - OT-14 (r78) the overdue rule: arrived at the lodge and standing outside (AtLodge) is finished; the allowance grows with the walk
//         from the release spot (the r77 overdue outings: released at run ends and far bases, walking at vanilla's pace)
// - OT-15 (r78) revenue parity: an outing party counted at the lift intake books the same arrival as one counted inside the lodge
// - OT-R78SRC the wiring of OT-14 (the release spot, the arrived read, the WARN's walk and party view)
// - OT-92 (r92) the targets line: our written lodges read back, the band's top targets (sort, text, partial band, keys)
// - OT-R92SRC the wiring of OT-92 (the snapshot job's reads, the fold, the band roll, the probe list)
// - OT-94 (r94) the fresh-load pull to our merged hotel: vanilla's preset target of a party with no hotel is no attraction choice (the
//         lodging state, the preset, the chosen share), the targets line's why per target, "(our merged)", the lodges' road edge
// - OT-R94SRC the wiring of OT-94 (the snapshot job's reads, the scan's counts, the purpose numbers against the lock)

using System;
using System.IO;
using SkiResortMod.Systems;
using O = SkiResortMod.Systems.SkiOutingRules;

namespace ResortBatch
{
    public static class OutingTests
    {
        private const string Tag = "outing/";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private const string SettingsFile = "mod/SkiResortMod/Settings/SkiResortSettings.cs";
        private const string LockFile = "tools/game-surface.lock";
        private static Func<bool, string, string, bool> s_Check;
        private static readonly uint Hour = (uint)Math.Floor(SkiDayRules.FramesPerHour);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Adoption();
            Stay();
            Deadline();
            Release();
            Skips();
            Ends();
            Bands();
            DayLine();
            DayInSteps();
            Price();
            Sources();
            RetakeR75();
            RevenueR75();
            WatchR75();
            SourcesR75();
            OverdueR78();
            ParityR78();
            SourcesR78();
            DoorR88();
            TargetsR92();
            SourcesR92();
            HotelPullR94();
            SourcesR94();
        }

        // OT-16 (r88): the r87 01-04 load saw 101 tourists at a lodge door against 484 on the same day without the load. The day line now
        // names who headed to our lodges and why those never at a door missed it (DoorMissOf: the door test's own order).
        private static void DoorR88()
        {
            const string W = "OT-16";
            s_Check(O.DoorMissOf(false, true, true, false, true, 500f, 60f) == DoorMiss.NoWalker, W, "no walker first (inside a building)");
            s_Check(O.DoorMissOf(true, true, true, false, false, 500f, 60f) == DoorMiss.InVehicle, W, "then a vehicle");
            s_Check(O.DoorMissOf(true, false, true, false, false, 500f, 60f) == DoorMiss.Hidden, W, "then hidden");
            s_Check(O.DoorMissOf(true, false, false, false, true, 5f, 60f) == DoorMiss.OtherTarget, W, "then another target");
            s_Check(O.DoorMissOf(true, false, false, true, true, 5f, 60f) == DoorMiss.Ours, W, "then in custody");
            s_Check(O.DoorMissOf(true, false, false, true, false, 60.5f, 60f) == DoorMiss.Far, W, "then farther than the radius");
            s_Check(O.DoorMissOf(true, false, false, true, false, 60f, 60f) == DoorMiss.None, W, "at the radius: at the door");
            s_Check(O.DoorMissOf(true, false, false, true, false, float.MaxValue, 60f) == DoorMiss.Far, W, "no distance: far");
            s_Check((int)DoorMiss.None == 0 && (int)DoorMiss.Far == 6 && (int)DoorMiss.Count == 7, W, "append-only numbers");
            var d = new SkiOutingDay();
            d.Reset(1u, false);
            d.Heading[0] = 3; d.NeverAtDoor[(int)DoorMiss.Hidden] = 2;
            d.Reset(2u, false);
            s_Check(SkiOutingDay.Sum(d.Heading) == 0 && SkiOutingDay.Sum(d.NeverAtDoor) == 0, W, "Reset clears heading and never at a door");
        }

        // OT-92 (r92): the r91 check saw the same outing volume after a fresh load of the 01-04 save (1356 against 1226 to any target) but our
        // lodges' part fell from 63 % to 26 %. The targets line names, per hour band, our written lodges' values as read back after our write and
        // the band's top targets (value, tourists, mean straight distance): the two inputs of vanilla's choice this mod can see.
        private static void TargetsR92()
        {
            const string W = "OT-92";
            long grand = SkiOutingTargets.KeyOf(565506, 1), merged = SkiOutingTargets.KeyOf(91461, 1), gone = SkiOutingTargets.KeyOf(700, 2);
            long hotel = SkiOutingTargets.KeyOf(10, 1), park = SkiOutingTargets.KeyOf(5, 1), unnamed = SkiOutingTargets.KeyOf(4, 1);
            Check(SkiOutingTargets.IndexOf(SkiOutingTargets.KeyOf(123456, 7)) == 123456 && SkiOutingTargets.VersionOf(SkiOutingTargets.KeyOf(123456, 7)) == 7 &&
                  SkiOutingTargets.VersionOf(SkiOutingTargets.KeyOf(1, int.MaxValue)) == int.MaxValue && SkiOutingTargets.IdOf(grand) == "565506:1" &&
                  SkiOutingTargets.KeyOf(1, 2) != SkiOutingTargets.KeyOf(2, 1), W, "an entity's index and version round-trip through the key");
            Check(SkiOutingTargets.HourOf(0) == "05" && SkiOutingTargets.HourOf(2) == "11" && SkiOutingTargets.HourOf(4) == "17" && SkiOutingTargets.HourOf(-1) == "--",
                  W, "the line's hour is the band's first hour");
            Check(!SkiOutingTargets.StartsPartial(0, 5.01) && SkiOutingTargets.StartsPartial(0, 5.3) && !SkiOutingTargets.StartsPartial(4, 17.2) &&
                  SkiOutingTargets.StartsPartial(4, 20.0) && !SkiOutingTargets.StartsPartial(-1, 3.0), W,
                  "a band rolled at its first hour is whole, a band first seen later (a load mid-band) is partial");

            var t = new SkiOutingTargets();
            Check(t.Band == -1, W, "a fresh measure has no band (the first tick starts one)");
            t.Reset(0, false);
            t.NoteRead(grand, false, 64, 64);
            t.NoteRead(grand, false, 64, 0);   // a read between vanilla's slice write and ours would show as the lowest
            t.NoteRead(grand, false, 64, 64);
            t.NoteRead(merged, true, 64, 85);
            t.NoteRead(gone, false, 64, -1);
            t.NoteTourist(hotel, 120, 100f, 1000f, false);
            t.NoteTourist(hotel, 120, 200f, 2000f, false);
            t.NoteTourist(hotel, 120, -1f, -1f, false);
            t.NoteTourist(grand, 64, 50f, 50f, true);
            t.NoteTourist(grand, 64, 50f, 50f, true);
            t.NoteTourist(grand, 64, 50f, 50f, true);
            t.NoteTourist(park, 200, 3000f, 900f, false);
            t.NoteTourist(unnamed, 200, 10f, 10f, false);
            var top = t.TopTargets(SkiOutingTargets.Top);
            Check(top.Count == 4 && top[0].Key == hotel && top[1].Key == grand && top[2].Key == unnamed && top[3].Key == park, W,
                  "sorted by tourists, then the higher value, then the lower key");
            Check(t.Tourists == 8 && t.Placed == 7 && t.NearN == 7 && t.TargetCount == 4, W, "tourists, placed and targets counted");
            string line = t.Line(k => k == hotel ? "Hotel" : k == grand ? "SkiLodgeGrand" : k == park ? "Park" : null);
            const string want = "band 05-08: our written lodges' attraction value read back after our write: 565506:1 written 64, read 64 (lowest 0, highest 64, " +
                                "3 read(s) with a value, 0 without a provider), 91461:1 (our merged) share 64, read 85 (lowest 85, highest 85, 1 read(s) with a value, " +
                                "0 without a provider), 700:2 written 64, read none (0 read(s) with a value, 1 without a provider); tourists on an outing heading out " +
                                "in this band 8 (distinct in the band; sent by vanilla to their party's own target 0, of a party with no hotel 0), with a known place 7, " +
                                "their mean straight distance to our nearest written lodge 580 m; " +
                                "targets 4, the top 8 by tourists: 1. Hotel 10:1, value 120, tourists 3 (sent by vanilla to their party's own target 0, parties with a hotel 0, their hotel gone 0, no hotel 0, sightseeing 0, visiting attractions 0, other 3), their mean straight distance 150 m; " +
                                "2. SkiLodgeGrand 565506:1 (our lodge), value 64, tourists 3 (sent by vanilla to their party's own target 0, parties with a hotel 0, their hotel gone 0, no hotel 0, sightseeing 0, visiting attractions 0, other 3), their mean straight distance 50 m; " +
                                "3. ? 4:1, value 200, tourists 1 (sent by vanilla to their party's own target 0, parties with a hotel 0, their hotel gone 0, no hotel 0, sightseeing 0, visiting attractions 0, other 1), their mean straight distance 10 m; " +
                                "4. Park 5:1, value 200, tourists 1 (sent by vanilla to their party's own target 0, parties with a hotel 0, their hotel gone 0, no hotel 0, sightseeing 0, visiting attractions 0, other 1), their mean straight distance 3000 m";
            Check(line == want, W, "the targets line's exact text: " + line);
            Check(!line.Contains("—"), W, "no em dash");

            for (int i = 0; i < 12; i++)
                t.NoteTourist(SkiOutingTargets.KeyOf(1000 + i, 1), i, -1f, -1f, false);
            Check(t.TopTargets(SkiOutingTargets.Top).Count == SkiOutingTargets.Top && t.TargetCount == 16, W, "the line names the top 8 of 16 targets");

            t.Reset(1, true);
            string empty = t.Line(null);
            Check(empty == "(partial band) band 08-11: our written lodges' attraction value read back after our write: none read; tourists on an outing heading " +
                           "out in this band 0 (distinct in the band; sent by vanilla to their party's own target 0, of a party with no hotel 0), with a known place 0, " +
                           "their mean straight distance to our nearest written lodge -; targets 0, " +
                           "the top 8 by tourists: none", W, "an empty partial band still writes its line: " + empty);
        }

        // OT-R92SRC: the wiring of OT-92
        private static void SourcesR92()
        {
            const string W = "OT-R92SRC";
            string snapF = Path.Combine(SystemsDir, "SkiOutingSnapSystem.cs"), outsF = Path.Combine(SystemsDir, "SkiRiderSystem.Outings.cs");
            string attrF = Path.Combine(SystemsDir, "SkiResortAttractivenessSystem.cs");
            foreach (string f in new[] { snapF, outsF, attrF, LockFile })
                if (!Check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string snap = File.ReadAllText(snapF), o = File.ReadAllText(outsF), a = File.ReadAllText(attrF), lk = File.ReadAllText(LockFile);
            Check(snap.Contains("Providers = GetComponentLookup<AttractivenessProvider>(isReadOnly: true)") &&
                  snap.Contains("probe.Read = Providers.TryGetComponent(probe.Lodge, out AttractivenessProvider ap) ? ap.m_Attractiveness : -1;") &&
                  snap.Contains("row.TargetValue = Providers.TryGetComponent(m.m_Target, out AttractivenessProvider tp) ? tp.m_Attractiveness : -1;"), W,
                  "the snapshot job reads the values (our lodges and every heading target), never the main thread");
            int fill = snap.IndexOf("FillProbe();", StringComparison.Ordinal), sched = snap.IndexOf("m_Handle = new SnapJob", StringComparison.Ordinal);
            Check(fill > 0 && sched > fill && snap.Contains("m_Attract.CopyWrites(m_ProbeLodges, m_ProbeValues, m_ProbeMerged);") &&
                  snap.Contains("(m_FrontProbe, m_BackProbe) = (m_BackProbe, m_FrontProbe);"), W,
                  "the probe list is filled from what WriteProviders writes before the job, and swapped with the snapshot");
            Check(a.Contains("internal void CopyWrites(List<Entity> buildings, List<int> values, List<bool> merged)") &&
                  a.Contains("merged.Add(m_MergedTier.ContainsKey(pair.Key));"), W, "the probe list is the anchored write's own list (merged buildings marked)");
            int tick = o.IndexOf("private void OutingTick(uint now)", StringComparison.Ordinal);
            Check(tick > 0 && o.IndexOf("OutingTargetsTick();", tick, StringComparison.Ordinal) > tick &&
                  o.IndexOf("OutingTargetsTick();", tick, StringComparison.Ordinal) < o.IndexOf("uint day = EntryDayNow();", tick, StringComparison.Ordinal), W,
                  "the band roll runs before the day roll on every intercept tick");
            Check(o.Contains("LogAfterFrame($\"Riders [outings] targets {SkiOutingTargets.HourOf(m_OutingTargets.Band)}: {m_OutingTargets.Line(m_OutingTargetName)}\");") &&
                  o.Contains("m_OutingTargets.Reset(band, SkiOutingTargets.StartsPartial(band, hour));") &&
                  o.Contains("if (band == m_OutingTargets.Band && m_OutingBandHeading.Add(row.Citizen))") &&
                  o.Contains("m_OutingTargets.NoteRead(SkiOutingTargets.KeyOf(p.Lodge.Index, p.Lodge.Version), p.Merged != 0, p.Written, p.Read, p.RoadEdge);"), W,
                  "one line per band, distinct tourists per band, the probe rows folded");
            Check(Count(o, "AttractivenessProvider>(") == Count(o, "HasComponent<Game.Buildings.AttractivenessProvider>("), W,
                  "the outing scan reads no provider value on the main thread (only the structural test of r90)");
            Check(lk.Contains("type Game.Buildings.AttractivenessProvider struct") &&
                  System.Text.RegularExpressions.Regex.IsMatch(lk, @"type Game\.Buildings\.AttractivenessProvider struct \S+ burst:[rw]:[^ ]*SkiOutingSnapSystem"), W,
                  "the lock names the snapshot job as a Burst reader of AttractivenessProvider");
        }

        // OT-94 (r94): the r93 check: after ANY fresh load of a 01-04 save our merged hotel was the top outing target (147-444 tourists per
        // band against 23-31 in the continuous run) with the same values. Vanilla: a hotel company that moves away is deleted without clearing
        // its guests' m_Hotel (CompanyMoveAwaySystem.cs:185-217, 1.7.0f1): the census's "other lodging". After a save and load they have no
        // hotel, and AddMeetingSystem.cs:94-99 then presets every new outing to the household's own Target (their old hotel building,
        // TouristFindTargetSystem.cs:140). Those outings are no attraction choice: the share metric counts only the chosen ones.
        private static void HotelPullR94()
        {
            const string W = "OT-94";
            Check(O.LodgingOf(true, true, true) == O.LodgingHotel && O.LodgingOf(true, true, false) == O.LodgingGone &&
                  O.LodgingOf(true, false, false) == O.LodgingNone && O.LodgingOf(false, true, true) == O.LodgingUnknown, W,
                  "lodging: a hotel with a property, a hotel company gone (no property), no hotel, not a tourist party");
            Check(O.LodgingUnknown == 0 && O.LodgingHotel == 1 && O.LodgingGone == 2 && O.LodgingNone == 3, W, "append-only lodging numbers");

            // one party whose hotel company moved away, through a save and a load
            byte inPlay = O.LodgingOf(true, true, false), afterLoad = O.LodgingOf(true, false, false);
            Check(!O.PresetByVanilla(inPlay, true, true), W,
                  "in play the party keeps its gone hotel: vanilla does not preset its outings (m_Hotel is not null), it chooses by attraction");
            Check(O.PresetByVanilla(afterLoad, true, true), W,
                  "after the load the same party has no hotel: its outing to its own Target (the old hotel) is vanilla's preset");
            Check(!O.PresetByVanilla(afterLoad, true, false) && !O.PresetByVanilla(afterLoad, false, false) &&
                  !O.PresetByVanilla(O.LodgingHotel, true, true) && !O.PresetByVanilla(O.LodgingUnknown, true, true), W,
                  "no preset: another target, no household Target, a party in a hotel, not a tourist party");
            Check(O.ChoseAttraction(true, false) && !O.ChoseAttraction(true, true) && !O.ChoseAttraction(false, false), W,
                  "chosen: an attraction building the party was not preset to");

            // the r93 shape in one band: continuous 6 of 10 chose our lodges; after a load 6 of 10 chose them and 8 more were preset to the hotel
            var cont = new SkiOutingDay();
            cont.Reset(1u, false);
            cont.HeadingAttraction[0] = 10; cont.Heading[0] = 6; cont.HeadingChosen[0] = 10; cont.HeadingOursChosen[0] = 6;
            var load = new SkiOutingDay();
            load.Reset(1u, true);
            load.HeadingAttraction[0] = 18; load.Heading[0] = 6; load.HeadingPreset[0] = 8; load.HeadingChosen[0] = 10; load.HeadingOursChosen[0] = 6;
            string a = cont.Line(true, 0, 0), b = load.Line(true, 0, 0);
            Check(a.Contains("our lodges' part of those 60 %") && b.Contains("our lodges' part of those 33 %"), W,
                  "the old share falls after the load (the preset outings counted as a choice)");
            Check(a.Contains("our lodges' part of the chosen ones 60 %") && b.Contains("our lodges' part of the chosen ones 60 %") &&
                  b.Contains("sent by vanilla to their party's own target (a party with no hotel) 8 ("), W,
                  "the chosen share is the same, the preset outings named apart");

            // the targets line: the why per target, our merged building named, a lodge's road edge
            long hotel = SkiOutingTargets.KeyOf(548297, 1), lodge = SkiOutingTargets.KeyOf(565505, 1), arena = SkiOutingTargets.KeyOf(110729, 1);
            var t = new SkiOutingTargets();
            t.Reset(0, false);
            t.NoteRead(lodge, false, 64, 64, 1);
            t.NoteRead(hotel, true, 64, 68, 1);
            Check(t.IsMerged(hotel) && !t.IsMerged(lodge) && !t.IsMerged(arena), W, "the merged building is known from the probe rows");
            Check(SkiOutingTargets.RoadEdgeText(1) == ", road edge yes" && SkiOutingTargets.RoadEdgeText(0) == ", road edge none" &&
                  SkiOutingTargets.RoadEdgeText(-1) == "", W, "the road edge words");
            t.NoteTourist(hotel, 68, 700f, 300f, false, O.PurposeSightseeing, O.LodgingNone, true, true);
            t.NoteTourist(hotel, 68, 900f, 500f, false, O.PurposeVisitAttractions, O.LodgingNone, true, true);
            t.NoteTourist(hotel, 68, 200f, 100f, false, O.PurposeVisitAttractions, O.LodgingHotel, false, true);
            t.NoteTourist(lodge, 64, 100f, 100f, true, O.PurposeVisitAttractions, O.LodgingGone, false, false);
            t.NoteTourist(arena, 88, 1000f, 400f, false, O.PurposeGoingHome, O.LodgingHotel, false, false);
            Check(t.Tourists == 5 && t.Preset == 2 && t.NoHotel == 2, W, "band totals: 2 of 5 preset, 2 of a party with no hotel");
            string line = t.Line(k => k == hotel ? "CCP6_CommercialHighSignature01" : k == lodge ? "SkiLodgeGrand" : k == arena ? "IceflakeArena01" : null);
            const string want = "band 05-08: our written lodges' attraction value read back after our write: 565505:1 written 64, read 64 (lowest 64, highest 64, " +
                                "1 read(s) with a value, 0 without a provider, road edge yes), 548297:1 (our merged) share 64, read 68 (lowest 68, highest 68, " +
                                "1 read(s) with a value, 0 without a provider, road edge yes); tourists on an outing heading out in this band 5 (distinct in the band; " +
                                "sent by vanilla to their party's own target 2, of a party with no hotel 2), with a known place 5, their mean straight distance to our " +
                                "nearest written lodge 280 m; targets 3, the top 8 by tourists: 1. CCP6_CommercialHighSignature01 548297:1 (our merged), a hotel, " +
                                "value 68, tourists 3 (sent by vanilla to their party's own target 2, parties with a hotel 1, their hotel gone 0, no hotel 2, " +
                                "sightseeing 1, visiting attractions 2, other 0), their mean straight distance 600 m; 2. IceflakeArena01 110729:1, value 88, tourists 1 " +
                                "(sent by vanilla to their party's own target 0, parties with a hotel 1, their hotel gone 0, no hotel 0, sightseeing 0, visiting " +
                                "attractions 0, other 1), their mean straight distance 1000 m; 3. SkiLodgeGrand 565505:1 (our lodge), value 64, tourists 1 (sent by " +
                                "vanilla to their party's own target 0, parties with a hotel 0, their hotel gone 1, no hotel 0, sightseeing 0, visiting attractions 1, " +
                                "other 0), their mean straight distance 100 m";
            Check(line == want, W, "the targets line's exact text: " + line);
            Check(!line.Contains("—") && !line.Contains(" (merged)"), W, "no em dash, the merged building is 'our merged'");
        }

        // OT-R94SRC: the wiring of OT-94
        private static void SourcesR94()
        {
            const string W = "OT-R94SRC";
            string snapF = Path.Combine(SystemsDir, "SkiOutingSnapSystem.cs"), outsF = Path.Combine(SystemsDir, "SkiRiderSystem.Outings.cs");
            foreach (string f in new[] { snapF, outsF, LockFile })
                if (!Check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string snap = File.ReadAllText(snapF), o = File.ReadAllText(outsF), lk = File.ReadAllText(LockFile);
            Check(snap.Contains("row.Purpose = (int)phases[m.m_Phase].m_TravelPurpose.m_Purpose;") &&
                  snap.Contains("row.Lodging = SkiOutingRules.LodgingOf(tourist, hotelSet, hotelSet && PropertyRenters.HasComponent(th.m_Hotel));") &&
                  snap.Contains("row.Preset = (byte)(SkiOutingRules.PresetByVanilla(row.Lodging, hasTarget, hasTarget && ht.m_Target == m.m_Target) ? 1 : 0);") &&
                  snap.Contains("probe.RoadEdge = Buildings.TryGetComponent(probe.Lodge, out Building lb) ? (lb.m_RoadEdge != Entity.Null ? 1 : 0) : -1;"), W,
                  "the snapshot job reads the why (purpose, lodging, preset) and the lodges' road edge, never the main thread");
            int why = snap.IndexOf("Why(entities[i], m, household, ref row);", StringComparison.Ordinal);
            int probe = snap.IndexOf("bool probe = heading && row.Tourist != 0;", StringComparison.Ordinal);
            Check(probe > 0 && why > probe, W, "the why is read for heading tourist parties only (once per meeting)");
            Check(o.Contains("if (preset && m_OutingPresetHeading.Add(row.Citizen))") &&
                  o.Contains("if (SkiOutingRules.ChoseAttraction(attraction, preset) && m_OutingChosenHeading.Add(row.Citizen))") &&
                  o.Contains("row.NearLodgeM, IsOutingLodge(row.Target), row.Purpose, row.Lodging, preset, row.TargetHotel != 0);") &&
                  o.Contains("p.Merged != 0, p.Written, p.Read, p.RoadEdge);"), W, "the scan counts the preset and chosen outings and passes the why on");
            Check(Count(o, "m_OutingPresetHeading.Clear();") == 2 && Count(o, "m_OutingChosenHeading.Clear();") == 2, W,
                  "the r94 day sets clear at a load and at the day roll");
            Check(lk.Contains("GoingHome=" + O.PurposeGoingHome + " ") && lk.Contains("Traveling=" + O.PurposeTraveling + " ") &&
                  lk.Contains("Sightseeing=" + O.PurposeSightseeing + " ") && lk.Contains("VisitAttractions=" + O.PurposeVisitAttractions + " "), W,
                  "the purpose numbers match the lock's Game.Citizens.Purpose line");
            Check(System.Text.RegularExpressions.Regex.IsMatch(lk, @"type Game\.Prefabs\.HaveCoordinatedMeetingData struct \S+ burst:r:[^ ]*SkiOutingSnapSystem") &&
                  System.Text.RegularExpressions.Regex.IsMatch(lk, @"type Game\.Common\.Target struct \S+ burst:r:[^ ]*SkiOutingSnapSystem") &&
                  System.Text.RegularExpressions.Regex.IsMatch(lk, @"type Game\.Buildings\.Building struct \S+ burst:r:[^ ]*SkiOutingSnapSystem"), W,
                  "the lock names the snapshot job as a Burst reader of the new reads");
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static int Count(string s, string what)
        {
            int n = 0;
            for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        // OT-1
        private static void Adoption()
        {
            Check(O.HeadsTo(O.StatusWaiting, true) && O.HeadsTo(O.StatusTraveling, true), "OT-1", "a meeting waiting or traveling to our lodge heads there");
            Check(!O.HeadsTo(O.StatusAttending, true) && !O.HeadsTo(O.StatusDone, true) && !O.HeadsTo(O.StatusTraveling, false) && !O.HeadsTo(7, true),
                  "OT-1", "attending, done, another target or an unknown status: no outing on the way");
            Check(O.AdoptsAsOuting(false, true, O.StatusTraveling, true) && O.AdoptsAsOuting(false, true, O.StatusWaiting, true), "OT-1",
                  "reload: a rider whose meeting still heads to its lodge is an outing skier again");
            Check(!O.AdoptsAsOuting(true, true, O.StatusTraveling, true), "OT-1", "reload: a claimed ski day (Leisure at the lodge) wins, never an outing");
            Check(!O.AdoptsAsOuting(false, false, O.StatusTraveling, true) && !O.AdoptsAsOuting(false, true, O.StatusAttending, true) &&
                  !O.AdoptsAsOuting(false, true, O.StatusDone, true) && !O.AdoptsAsOuting(false, true, O.StatusTraveling, false), "OT-1",
                  "reload: no meeting, a meeting that attends or is done, or another target: no outing (the rider is released the plain way)");
            // a guest taken on its arrival is in the lodge for vanilla (CurrentBuilding): its meeting is over long before its day
            Check(O.AdoptsAsOuting(false, false, -1, false, true) && O.AdoptsAsOuting(false, true, O.StatusAttending, true, true) &&
                  O.AdoptsAsOuting(false, true, O.StatusDone, true, true), "OT-1", "reload: a tourist that arrived keeps its outing after its meeting ended");
            Check(!O.AdoptsAsOuting(true, false, -1, false, true) && !O.AdoptsAsOuting(false, false, -1, false, false) &&
                  O.AdoptsAsOuting(false, true, O.StatusTraveling, true, false), "OT-1", "reload: a claimed day still wins, and one on its way is read from its meeting");
        }

        // OT-2
        private static void Stay()
        {
            // the stay is by level; the two-argument form is the blue band (StayMinByTier[1]..StayMaxByTier[1])
            uint lo = (uint)Math.Floor(O.StayMinByTier[1] * SkiDayRules.FramesPerHour), hi = (uint)Math.Floor(O.StayMaxByTier[1] * SkiDayRules.FramesPerHour);
            bool inBand = true, sameDraw = true;
            int differs = 0, low = 0, high = 0;
            double mid = (lo + hi) / 2.0;
            for (uint c = 1; c <= 2000; c++)
            {
                uint s = O.StayFrames(c * 2654435761u, 740000u);
                inBand &= s >= lo && s <= hi;
                sameDraw &= s == O.StayFrames(c * 2654435761u, 740000u);
                if (s != O.StayFrames(c * 2654435761u, 740001u))
                    differs++;
                if (s < mid) low++; else high++;
            }
            Check(inBand, "OT-2", $"every stay lies in {O.StayMinByTier[1]}-{O.StayMaxByTier[1]} game hours");
            Check(sameDraw, "OT-2", "the same citizen and day draws the same stay (a reload the same day)");
            Check(differs > 1900, "OT-2", $"another day draws another stay ({differs} of 2000 differ)");
            Check(low > 800 && high > 800, "OT-2", $"the draws spread over the band ({low} short, {high} long)");
        }

        // OT-3
        private static void Deadline()
        {
            uint now = 1_000_000u, closing = now + 7 * Hour;
            Check(O.Deadline(now, 3 * Hour, true, closing) == now + 3 * Hour, "OT-3", "the stay ends before the closing: now + stay");
            Check(O.Deadline(now, 9 * Hour, true, closing) == closing, "OT-3", "a stay past the closing ends at the closing");
            Check(O.Deadline(now, 7 * Hour, true, closing) == closing, "OT-3", "a stay ending at the closing: the closing");
            Check(O.Deadline(now, 3 * Hour, false, 0u) == now, "OT-3", "out of hours: now (the intercept refuses it, an adopted rider leaves)");
            uint w = uint.MaxValue - 500u;
            Check(O.Deadline(w, 3 * Hour, true, w + 2 * Hour) == unchecked(w + 2 * Hour), "OT-3", "wrapping frames: the closing caps");
            Check(O.Deadline(w, 3 * Hour, true, w + 5 * Hour) == unchecked(w + 3 * Hour), "OT-3", "wrapping frames: the stay");
        }

        // OT-4
        private static void Release()
        {
            Check(O.EndsLeisure(true, false) && !O.EndsLeisure(false, false), "OT-4", "a claimed ski day: the release past its deadline ends the visit (as before)");
            Check(!O.EndsLeisure(true, true) && !O.EndsLeisure(false, true), "OT-4", "an outing's release never ends a Leisure: the outing ends the vanilla way");
            Check(O.MayLunch(true, false) && !O.MayLunch(true, true) && !O.MayLunch(false, false), "OT-4", "only claimed day skiers lunch");
        }

        // OT-5
        private static void Skips()
        {
            Check(O.SoloSkip(false, true, true, true, true) == OutingSkip.Off, "OT-5", "option off: Off first");
            Check(O.SoloSkip(true, false, false, false, false) == OutingSkip.NoLift, "OT-5", "no open lift in reach");
            Check(O.SoloSkip(true, true, false, true, true) == OutingSkip.Late && O.SoloSkip(true, true, true, false, true) == OutingSkip.Late, "OT-5",
                  "too late (the intercept's day left or MayBoard)");
            Check(O.SoloSkip(true, true, true, true, false) == OutingSkip.Other, "OT-5", "no seat: other");
            Check(O.SoloSkip(true, true, true, true, true) == OutingSkip.None, "OT-5", "taken");
            Check((int)OutingSkip.None == 0 && (int)OutingSkip.Off == 1 && (int)OutingSkip.Group == 2 && (int)OutingSkip.NoLift == 3 &&
                  (int)OutingSkip.Late == 4 && (int)OutingSkip.Other == 5 && (int)OutingSkip.Price == 6 && (int)OutingSkip.Again == 7 &&
                  (int)OutingSkip.Count == 8, "OT-5",
                  "the reasons' values (append only)");
        }

        // OT-10
        private static void Price()
        {
            const int day = 740300;
            Check(O.FirstSkip(false, true) == OutingSkip.Off && O.FirstSkip(true, true) == OutingSkip.Price && O.FirstSkip(true, false) == OutingSkip.None,
                  "OT-10", "the option off first, then the price, then the lift rules");
            int defaultPrice = SkiMoneyRules.TicketPriceDefault;
            bool atDefault = false, gateClosed = false, dest = false, same = true;
            int turned200 = 0, n = 4000;
            for (int h = 1; h <= n; h++)
            {
                atDefault |= O.TurnedAwayByPrice(true, false, defaultPrice, 0, 1.0, h, 1, day);
                gateClosed |= O.TurnedAwayByPrice(false, false, 200, 0, 1.0, h, 1, day);
                dest |= O.TurnedAwayByPrice(true, true, 200, 0, 1.0, h, 1, day);
                bool t = O.TurnedAwayByPrice(true, false, 200, 0, 1.0, h, 1, day);
                same &= t == SkiDayRules.PartyWalksAway(true, false, 200, 0, 1.0, h, 1, day) && t == O.TurnedAwayByPrice(true, false, 200, 0, 1.0, h, 1, day);
                if (t)
                    turned200++;
            }
            Check(!atDefault, "OT-10", $"at the default ticket ({defaultPrice}) no party walks away (factor 1, no roll)");
            Check(!gateClosed, "OT-10", "a gate that charges nothing turns nobody away (the job books it Free first)");
            Check(!dest, "OT-10", "a party on a destination pass never walks away");
            Check(same, "OT-10", "the gate's own rule (PartyWalksAway, outing): one answer per household and day, the same at the door and the gate");
            double share = turned200 / (double)n, want = 1.0 - SkiDayRules.PartyPriceFactor(200, 0, 1.0);
            Check(Math.Abs(share - want) < 0.03, "OT-10", $"at 200 about {want:0.00} walk away ({share:0.000})");
            bool tolerant = false;
            for (int h = 1; h <= n; h++)
                tolerant |= O.TurnedAwayByPrice(true, false, 200, 100, 1.0, h, 1, day);
            Check(!tolerant, "OT-10", "the area's price tolerance raises the threshold (tolerance 100: nobody walks away at 200)");
        }

        // OT-6
        private static void Ends()
        {
            Check(!O.Finished(true, true, O.StatusTraveling, 0, 0, true) && !O.Finished(true, true, O.StatusWaiting, 0, 0, true), "OT-6",
                  "still on its way, same phase and target: watched on");
            Check(O.Finished(true, true, O.StatusAttending, 0, 0, true), "OT-6", "the outing ends: everyone inside, the meeting attends");
            Check(O.Finished(true, true, O.StatusDone, 0, 0, true) && O.Finished(false, false, 0, 0, 0, true), "OT-6", "done or deleted: ended");
            Check(O.Finished(true, false, O.StatusTraveling, 0, 0, true), "OT-6", "the citizen left the meeting: ended for it");
            Check(O.Finished(true, true, O.StatusWaiting, 1, 0, false) && O.Finished(true, true, O.StatusTraveling, 0, 0, false), "OT-6",
                  "the next phase or another target: the lodge part is over");
            uint at = 5_000_000u, two = (uint)Math.Floor(O.OverdueHours * SkiDayRules.FramesPerHour);
            Check(!O.Overdue(at + two - 1u, at) && O.Overdue(at + two, at), "OT-6", "overdue from OverdueHours after the release");
            Check(O.Overdue(unchecked(uint.MaxValue - 10u + two), uint.MaxValue - 10u) && !O.Overdue(uint.MaxValue - 10u + 5u, uint.MaxValue - 10u), "OT-6",
                  "wrapping frames");
        }

        // OT-7
        private static void Bands()
        {
            Check(O.HourBand(4.99) == -1 && O.HourBand(5.0) == 0 && O.HourBand(7.99) == 0 && O.HourBand(8.0) == 1 && O.HourBand(11.0) == 2 &&
                  O.HourBand(14.0) == 3 && O.HourBand(16.99) == 3 && O.HourBand(17.0) == 4 && O.HourBand(21.99) == 4 && O.HourBand(22.0) == -1 &&
                  O.HourBand(double.NaN) == -1, "OT-7", "05-08, 08-11, 11-14, 14-17, 17-22, else none");
            Check(O.BandName(0) == "05-08" && O.BandName(4) == "17-21" && O.BandName(-1) == "--" && O.Bands == 5, "OT-7", "band names");
        }

        // OT-8
        private static void DayLine()
        {
            var d = new SkiOutingDay();
            d.Reset(740123u, false);
            d.Seen[1] = 10; d.Seen[2] = 5;
            d.Taken[1] = 6; d.Taken[2] = 3;
            d.Released[3] = 7; d.Released[4] = 2;
            d.Skips[(int)OutingSkip.Group] = 2; d.Skips[(int)OutingSkip.Late] = 1; d.Skips[(int)OutingSkip.Price] = 1;
            d.TakenParties = 2; d.ReleasedAtLodge = 8; d.ReleasedElsewhere = 1; d.Finished = 8; d.Overdue = 0; d.Adopted = 1;
            d.Again = 7; d.FinishedInLodge = 3; d.FinishedMovedOn = 2; d.FinishedGone = 1;   // r75
            d.FinishedAtLodge = 2;   // r78 (3 + 2 + 2 + 1 = the 8 finished)
            d.Heading[0] = 4; d.Heading[1] = 20;   // r88
            d.NeverAtDoor[(int)DoorMiss.NoWalker] = 3; d.NeverAtDoor[(int)DoorMiss.InVehicle] = 2; d.NeverAtDoor[(int)DoorMiss.Far] = 1;
            d.HeadingAny[0] = 30; d.HeadingAny[1] = 50; d.HeadingAttraction[0] = 10; d.HeadingAttraction[1] = 38;   // r90
            d.HeadingPreset[0] = 4; d.HeadingPreset[1] = 12; d.HeadingChosen[0] = 6; d.HeadingChosen[1] = 26;       // r94
            d.HeadingOursChosen[0] = 4; d.HeadingOursChosen[1] = 20;
            string line = d.Line(true, 0, 1);
            const string want = "sightseeing tourists ski on: tourists on an outing heading to our lodges in lift hours 24 (05-08 4, 08-11 20, 11-14 0, 14-17 0, 17-21 0), " +
                                "never at a lodge door 6 (inside a building or not walking 3, in a vehicle 2, hidden 0, walking to another target 0, in custody 0, " +
                                "farther than the door 1, other 0); tourists on an outing on their way to any target in lift hours 80 (05-08 30, 08-11 50, 11-14 0, 14-17 0, " +
                                "17-21 0), to a building with an attraction value 48 (05-08 10, 08-11 38, 11-14 0, 14-17 0, 17-21 0), our lodges' part of those 50 %; " +
                                "of the ones on their way, sent by vanilla to their party's own target (a party with no hotel) 16 (05-08 4, 08-11 12, 11-14 0, " +
                                "14-17 0, 17-21 0), on their way to a building with an attraction value they chose 32 (05-08 6, 08-11 26, 11-14 0, 14-17 0, 17-21 0), " +
                                "our lodges' part of the chosen ones 75 %; " +
                                "tourists on an outing at a lodge door in lift hours 15 (05-08 0, 08-11 10, 11-14 5, 14-17 0, " +
                                "17-21 0), taken into custody 9 (2 families; 05-08 0, 08-11 6, 11-14 3, 14-17 0, 17-21 0), not taken 4 (option off 0, " +
                                "ticket price 1, group could not ride 2, no open lift in reach 0, too late in the day 1, other 0); released 9 (05-08 0, 08-11 0, 11-14 0, 14-17 7, " +
                                "17-21 2: 8 at their lodge, 1 elsewhere), back at a lodge door and not taken again 7; after a release 8 outings finished " +
                                "(3 inside their lodge, 2 arrived at their lodge and waiting outside it, 2 on a new trip, 1 gone from the city), 0 overdue " +
                                "(on the way 2 game hours plus the walk from the release spot after the release), 1 still watched; 1 adopted at a load; 0 outing skiers in custody now";
            Check(line == want, "OT-8", "the day line's exact text: " + line);
            Check(!line.Contains("—"), "OT-8", "no em dash");
            d.Partial = true;
            Check(d.Line(false, 2, 0).StartsWith("(partial day) sightseeing tourists ski off:", StringComparison.Ordinal), "OT-8", "partial day and option off");
            d.Reset(740124u, false);
            Check(SkiOutingDay.Sum(d.HeadingAny) == 0 && SkiOutingDay.Sum(d.HeadingAttraction) == 0, "OT-90", "the reset clears the r90 counts");
            Check(SkiOutingDay.Sum(d.HeadingPreset) == 0 && SkiOutingDay.Sum(d.HeadingChosen) == 0 && SkiOutingDay.Sum(d.HeadingOursChosen) == 0, "OT-94",
                  "the reset clears the r94 counts");
            Check(SkiOutingDay.SharePct(24, 48) == 50 && SkiOutingDay.SharePct(1, 3) == 33 && SkiOutingDay.SharePct(2, 3) == 67 &&
                  SkiOutingDay.SharePct(5, 0) == -1 && SkiOutingDay.ShareText(0, 0) == "-" && SkiOutingDay.ShareText(350, 700) == "50 %", "OT-90",
                  "our part in whole percent, '-' for no tourist heading to an attraction");
            Check(d.Day == 740124u && !d.Partial && SkiOutingDay.Sum(d.Seen) == 0 && SkiOutingDay.Sum(d.Taken) == 0 && SkiOutingDay.Sum(d.Released) == 0 &&
                  SkiOutingDay.Sum(d.Skips) == 0 && d.TakenParties + d.ReleasedAtLodge + d.ReleasedElsewhere + d.Finished + d.Overdue + d.Adopted == 0 &&
                  d.Again + d.FinishedInLodge + d.FinishedMovedOn + d.FinishedGone + d.FinishedAtLodge == 0,
                  "OT-8", "Reset starts the next day at zero");
            Check(new SkiOutingDay().Day == uint.MaxValue, "OT-8", "a fresh measure has no day yet (the first tick of a load sets it)");
        }

        // OT-9
        private static void DayInSteps()
        {
            const uint hash = 0x5eed1234u, day = 740200u;
            uint ten = 10 * Hour, closing = (uint)Math.Floor(16.5 * SkiDayRules.FramesPerHour);
            // taken at 10:00 at the lodge door
            uint stay = O.StayFrames(hash, day);
            uint dl = O.Deadline(ten, stay, true, closing);
            Check(dl == ten + stay && dl < closing, "OT-9", "10:00: taken, its stay ends by " + dl / (double)Hour);
            // saved at 12:00 and reloaded: nothing saved, the meeting is still Traveling to the lodge -> an outing again, a fresh stay from
            // now (the same draw), never past the closing
            uint noon = 12 * Hour;
            Check(O.AdoptsAsOuting(false, true, O.StatusTraveling, true), "OT-9", "12:00 reload: adopted as an outing skier from its meeting");
            uint dl2 = O.Deadline(noon, O.StayFrames(hash, day), true, closing);
            Check(dl2 <= closing && dl2 >= dl, "OT-9", "12:00 reload: the new deadline never passes the closing (it may extend the stay)");
            // reloaded after the closing: the deadline is now, the rider leaves at the next line pass
            Check(O.Deadline(17 * Hour, stay, false, 0u) == 17 * Hour, "OT-9", "17:00 reload: the deadline is now (it goes home)");
            // released at its lodge past the deadline: its Leisure stays, the meeting still travels (it walks in), then attends: ended
            Check(!O.EndsLeisure(true, true), "OT-9", "the release keeps the Leisure");
            Check(!O.Finished(true, true, O.StatusTraveling, 0, 0, true), "OT-9", "just released: the meeting still travels (it walks into the lodge)");
            Check(O.Finished(true, true, O.StatusAttending, 0, 0, true) && !O.Overdue(dl + Hour, dl), "OT-9",
                  "an hour later the meeting attends: the outing finishes, not overdue");
        }

        // OT-SRC
        private static void Sources()
        {
            string day = Path.Combine(SystemsDir, "SkiRiderSystem.Day.cs"), outs = Path.Combine(SystemsDir, "SkiRiderSystem.Outings.cs");
            string core = Path.Combine(SystemsDir, "SkiRiderSystem.cs"), party = Path.Combine(SystemsDir, "SkiRiderSystem.Party.cs");
            string lunch = Path.Combine(SystemsDir, "SkiRiderSystem.Lunch.cs"), graph = Path.Combine(SystemsDir, "SkiCarrierSystem.Graph.cs");
            string[] all = { day, outs, core, party, lunch, graph, SettingsFile, LockFile };
            foreach (string f in all)
                if (!Check(File.Exists(f), "OT-SRC", f + " missing (run from the repo root)"))
                    return;
            string d = File.ReadAllText(day), o = File.ReadAllText(outs), c = File.ReadAllText(core), p = File.ReadAllText(party);
            string lu = File.ReadAllText(lunch), g = File.ReadAllText(graph), st = File.ReadAllText(SettingsFile);
            string lk = File.ReadAllText(LockFile);
            Check(st.Contains("DefaultSightseeingSki = true") && st.Contains("SightseeingSki = DefaultSightseeingSki;") &&
                  st.Contains("public bool SightseeingSki { get; set; }"), "OT-SRC", "the option is on by default and reset to it");
            Check(lk.Contains("MeetingStatus enum") && lk.Contains("Waiting=0 Traveling=1 Attending=2 Done=3") && O.StatusWaiting == 0 &&
                  O.StatusTraveling == 1 && O.StatusAttending == 2 && O.StatusDone == 3, "OT-SRC", "the status numbers match the lock line");
            Check(d.Contains("m_OutingPassOn = SkiResortMod.Settings.SkiResortSettings.SightseeingSkiOn;") && Count(o, "SkiResortSettings.SightseeingSkiOn") == 2 &&
                  o.Contains("SkiOutingRules.DoorSkip(m_OutingPassOn,"), "OT-SRC",
                  "the pass reads the option once; off, the scan only counts (the day line and the dev read also show the option)");
            Check(p.Contains("bool outingHere = !claimedHere && m_OutingPassOn") && p.Contains("!OutingTurnedAway(citizen, lodge)"), "OT-SRC",
                  "a family takes outing members only with the option on and the price paid");
            string tk = Path.Combine(SystemsDir, "SkiLiftTicketSystem.cs");
            if (Check(File.Exists(tk), "OT-SRC", tk + " missing"))
            {
                string t = File.ReadAllText(tk);
                Check(t.Contains("SkiOutingRules.TurnedAwayByPrice(open, onDest, ap.R.Ticket, tolerance, worth, household.Index, household.Version, JobDayKeyNow())") &&
                      t.Contains("int seasonKey = JobSeasonKeyNow();") && t.Contains("LessonDay = JobDayKeyNow(),") &&
                      t.Contains("bool asked = q.Outing != 0 && q.LetIn == 0;") &&   // a party that the door let in is not asked again
                      t.Contains("SkiDayRules.PartyWalksAway(asked, onDest, price, ds.PriceTolerance, partyWorth"), "OT-SRC",
                      "the door check reuses the gate's rule and the job's season and day keys");
                Check(o.Contains("m_Tickets.OutingWalksAway(sign, row.Household, row.PartyMoney, row.PartySize)") && o.Contains("SkiOutingRules.DoorSkip(m_OutingPassOn, takenToday, m_OutingPassOn && !takenToday && OutingTurnedAway(citizen, lodge))"),
                      "OT-SRC", "the scan asks the ticket system at the door");
            }
            Check(c.Contains("SkiOutingRules.EndsLeisure(endVisit, r.Outing)") && lu.Contains("SkiOutingRules.MayLunch(r.Day, r.Outing)"), "OT-SRC",
                  "the release and the lunch use the rules");
            string rest = File.ReadAllText(Path.Combine(SystemsDir, "SkiCarrierSystem.Rest.cs"));   // DeadlineOf
            Check(Count(g, "m_Riders.OutingSkierDeadline(") == 1 && Count(g, "DeadlineOf(c.Body, out uint deadline)") == 1 && Count(rest, "m_Riders.OutingSkierDeadline(") == 1, "OT-SRC", "both carrier deadline reads take the outing stay");
            int od = o.IndexOf("internal bool OutingSkierDeadline(", StringComparison.Ordinal);
            string odBody = od < 0 ? "" : o.Substring(od, 700);
            Check(odBody.Contains("m_OnCarrier.TryGetValue(creature") && odBody.Contains("m_Riders.TryGetValue(creature, out Rider r) && r.Day && r.Outing") &&
                  odBody.Contains("deadline = r.Deadline;"), "OT-SRC",
                  "the stay is known on the chair too: the top's choice (GatherTransfers) runs before the skier has its day note, else no visitor ever changes lifts");
            Check(d.Contains("SkiOutingRules.AdoptsAsOuting") == false && o.Contains("SkiOutingRules.AdoptsAsOuting(false, has,") &&
                  d.Contains("if (!AdoptsOuting(r.Citizen, r.Lodge))"), "OT-SRC", "AdoptDay falls back to the outing adoption");
            Check(o.Contains("CitizenFlags.Tourist) != 0 && ArrivedAt(citizen, lodge)") && o.Contains("&& ours, inLodge)"), "OT-SRC",
                  "the adoption reads an arrived tourist from its building, never a resident or a worker");
            Check(d.Contains("OutingTick(now);") && d.IndexOf("OutingTick(now);", StringComparison.Ordinal) < d.IndexOf("if (!IntakeHours())", StringComparison.Ordinal),
                  "OT-SRC", "the day roll runs before the hours gate (the line is logged at midnight; silence is impossible)");
            Check(o.Contains("LogAfterFrame($\"Riders [outings] {m_OutingDay.Day}:"), "OT-SRC", "the day line (r101: after the frame's timer)");
            // the follow-up's risk 1: no main-thread wait on MeetingSystem's jobs (the snapshot is read in a job on the Dependency)
            string snap = Path.Combine(SystemsDir, "SkiOutingSnapSystem.cs");
            if (Check(File.Exists(snap), "OT-SRC", snap + " missing"))
            {
                string sn = File.ReadAllText(snap);
                Check(sn.Contains(".Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));") && sn.Contains("Dependency = m_Handle;") &&
                      sn.Contains("if (!m_Handle.IsCompleted)") && sn.Contains("[BurstCompile]"), "OT-SRC",
                      "the snapshot job runs on the system's Dependency and is harvested only once complete (no wait)");
                int now0 = o.IndexOf("private bool MeetingOfNow(", StringComparison.Ordinal), now1 = o.IndexOf("private bool AdoptsOuting(", StringComparison.Ordinal);
                bool inside = now0 > 0 && now1 > now0;
                foreach (string read in new[] { "out CoordinatedMeeting ", "GetBuffer<CoordinatedMeetingAttendee>", "out AttendingMeeting " })
                {
                    int at = o.IndexOf(read, StringComparison.Ordinal);
                    inside &= Count(o, read) == 1 && at > now0 && at < now1;
                }
                Check(inside && Count(o, "MeetingOfNow(") == 2 && o.Contains("return OutingSnap.TryRow(citizen, out row);") && !o.Contains("ToComponentDataArray"),
                      "OT-SRC", "the rider side reads a meeting through the EntityManager only in MeetingOfNow (no snapshot yet)");
                Check(o.Contains("private bool OutingScanDue() => OutingSnap.Ready && OutingSnap.Heading.Length > 0;") &&
                      o.Contains("return OutingSnap.TryRow(citizen, out OutingMeetingRow row) && row.Tourist != 0"), "OT-SRC",
                      "no outing is taken without a snapshot (scan and families)");
            }
            string[] notes = Directory.GetFiles(SystemsDir, "SkiRiderSystem*.cs");
            int copies = 0;
            foreach (string f in notes)
                copies += Count(File.ReadAllText(f), "r.Deadline = d.Deadline;");
            Check(copies == 1, "OT-SRC", $"day notes come back through TakeDayNote only ({copies} copies of the deadline)");
        }

        // OT-11 (r75): the re-take loop. r73: 1548 intakes for 513 distinct tourists, 1469 releases (a tourist released at its lodge was
        // taken again at the same door).
        private static void RetakeR75()
        {
            Check(O.DoorSkip(false, true, true) == OutingSkip.Off && O.DoorSkip(false, false, false) == OutingSkip.Off, "OT-11", "option off: Off first");
            Check(O.DoorSkip(true, true, false) == OutingSkip.Again && O.DoorSkip(true, true, true) == OutingSkip.Again, "OT-11",
                  "taken today: Again, before the price (a taken party paid already; no second roll)");
            Check(O.DoorSkip(true, false, true) == OutingSkip.Price && O.DoorSkip(true, false, false) == OutingSkip.None, "OT-11",
                  "not taken today: the price, then the lift rules (FirstSkip)");
            // the r73 day replayed: 513 tourists, each at its lodge door 3 times (arrival, then back after each release)
            var taken = new System.Collections.Generic.HashSet<int>();
            int intakes = 0;
            for (int visit = 0; visit < 3; visit++)
                for (int c = 0; c < 513; c++)
                    if (O.DoorSkip(true, taken.Contains(c), false) == OutingSkip.None && taken.Add(c))
                        intakes++;
            Check(intakes == 513, "OT-11", $"the r73 day: one intake per tourist ({intakes} of 513; r73 had 1548)");
            // a reload at noon: the adopted riders count as taken today (NoteOutingAdopted), so their walk back in is no second intake
            var afterLoad = new System.Collections.Generic.HashSet<int> { 7, 8 };   // adopted
            Check(O.DoorSkip(true, afterLoad.Contains(7), false) == OutingSkip.Again && O.DoorSkip(true, afterLoad.Contains(9), false) == OutingSkip.None,
                  "OT-11", "after a load: an adopted rider is not taken again; a new tourist is");
            // the next day: the roll clears the set, the tourist may ski again
            taken.Clear();
            Check(O.DoorSkip(true, taken.Contains(3), false) == OutingSkip.None, "OT-11", "the next day: taken again (the day roll clears the set)");
        }

        // OT-12 (r75): revenue. r73: ON counted 146 outing arrivals against OFF's 616 (the meeting turned Attending hours after the intake or
        // never), ski income 81.8k against 187.3k.
        private static void RevenueR75()
        {
            int tr = O.StatusTraveling, at = O.StatusAttending;
            Check(O.PartyArrival(at, false, false) == O.PartyCount, "OT-12", "Attending counts, as before r75");
            Check(O.PartyArrival(tr, true, false) == O.PartyCount, "OT-12", "Traveling with a member in our custody at the lodge: the intake is the arrival");
            Check(O.PartyArrival(tr, false, false) == O.PartyNone && O.PartyArrival(O.StatusWaiting, true, false) == O.PartyNone &&
                  O.PartyArrival(O.StatusDone, true, false) == O.PartyNone, "OT-12", "Traveling with nobody in custody, Waiting, Done: no arrival");
            Check(O.PartyArrival(tr, true, true) == O.PartyMarkOnly && O.PartyArrival(at, false, true) == O.PartyMarkOnly &&
                  O.PartyArrival(O.StatusDone, false, true) == O.PartyNone, "OT-12",
                  "a member adopted from a save: the day sets only (counted at its intake before the save)");
            // exactly once over a party's life: in custody 5 scans, released and walking 2, then Attending 3 (the job's sets replayed)
            int[] statuses = { tr, tr, tr, tr, tr, tr, tr, at, at, at };
            bool[] custody = { true, true, true, true, true, false, false, false, false, false };
            int arrivals = 0, people = 0;
            bool before = false, counted = false;
            for (int s = 0; s < statuses.Length; s++)
            {
                int how = O.PartyArrival(statuses[s], custody[s], false);
                bool now = how == O.PartyCount;
                if (now && !before)
                {
                    int p = SkiMoneyRules.OutingPeople(3, counted ? 3 : 0, 0, out bool _);
                    counted = true;
                    if (p > 0)
                    {
                        arrivals++;
                        people += p;
                    }
                }
                before = now;
            }
            Check(arrivals == 1 && people == 3, "OT-12", $"one arrival of 3 people over the party's life ({arrivals} arrivals, {people} people): the day set stops the second");
            // ON vs OFF with the r73 day's parties: OFF counts every party that attends (616). ON takes 513 at the door; 103 walk in as vanilla.
            // Before r75, ON counted only the parties that reached Attending (146 of the taken + the 103). Now every taken party counts.
            int off = 616, takenParties = 513, walkIn = off - takenParties, attendedAfterCustody = 146 - walkIn;
            int onBefore = 0, onNow = 0;
            for (int p = 0; p < takenParties; p++)
            {
                bool attends = p < attendedAfterCustody;
                if (attends) onBefore++;
                if (O.PartyArrival(tr, true, false) == O.PartyCount) onNow++;   // counted at the intake
            }
            onBefore += walkIn;
            onNow += walkIn;
            Check(onNow >= off && onBefore < off, "OT-12", $"the bar: ON counts at least OFF ({onNow} >= {off}; before r75 {onBefore})");
        }

        // OT-13 (r75): the release watch. r73: 139 overdue, every WARN either "creature targets X, in a vehicle" (a vanilla trip after the
        // lodge) or "no creature" (the citizen gone from the city, still listed in the meeting).
        private static void WatchR75()
        {
            Check(O.PlaceOf(false, false, false, false, false) == OutingPlace.Gone, "OT-13", "the citizen no longer exists: gone");
            Check(O.PlaceOf(true, true, true, false, false) == OutingPlace.InLodge, "OT-13", "inside its lodge (the meeting waits for others)");
            Check(O.PlaceOf(true, true, false, false, false) == OutingPlace.MovedOn, "OT-13", "inside another building: moved on");
            Check(O.PlaceOf(true, false, false, true, false) == OutingPlace.MovedOn, "OT-13", "a creature that targets another building (the r73 'in a vehicle' WARN)");
            Check(O.PlaceOf(true, false, false, true, true) == OutingPlace.OnWay, "OT-13", "a creature that still targets the lodge: on its way");
            Check(O.PlaceOf(true, false, false, false, false) == OutingPlace.Limbo, "OT-13", "no creature, no building: limbo");
            Check(O.PlaceEnds(OutingPlace.InLodge) && O.PlaceEnds(OutingPlace.MovedOn) && O.PlaceEnds(OutingPlace.Gone) &&
                  !O.PlaceEnds(OutingPlace.OnWay) && !O.PlaceEnds(OutingPlace.Limbo), "OT-13",
                  "inside, on a new trip or gone: finished, never overdue; on its way or limbo: watched, overdue after OverdueHours");
            Check((int)OutingPlace.OnWay == 0 && (int)OutingPlace.InLodge == 1 && (int)OutingPlace.MovedOn == 2 && (int)OutingPlace.Gone == 3 &&
                  (int)OutingPlace.Limbo == 4, "OT-13", "the places' values");
        }

        // OT-R75SRC: the wiring of OT-11..OT-13 and the snapshot line
        private static void SourcesR75()
        {
            string dir = SystemsDir;
            string outs = Path.Combine(dir, "SkiRiderSystem.Outings.cs"), day = Path.Combine(dir, "SkiRiderSystem.Day.cs"), car = Path.Combine(dir, "SkiRiderSystem.Carriers.cs");
            string party = Path.Combine(dir, "SkiRiderSystem.Party.cs"), guests = Path.Combine(dir, "SkiGuestCounterSystem.cs"), snap = Path.Combine(dir, "SkiOutingSnapSystem.cs");
            foreach (string f in new[] { outs, day, car, party, guests, snap })
                if (!Check(File.Exists(f), "OT-R75SRC", f + " missing (run from the repo root)"))
                    return;
            string o = File.ReadAllText(outs), d = File.ReadAllText(day), c = File.ReadAllText(car), p = File.ReadAllText(party);
            string g = File.ReadAllText(guests), s = File.ReadAllText(snap);
            Check(o.Contains("bool takenToday = m_OutingTaken.Contains(citizen);") && o.Contains("if (why == OutingSkip.Again)") &&
                  o.Contains("m_OutingDay.Again++;"), "OT-R75SRC", "the scan refuses a citizen taken today and counts it once");
            int ad0 = o.IndexOf("private void NoteOutingAdopted(Entity citizen)", StringComparison.Ordinal);
            Check(ad0 > 0 && o.IndexOf("m_OutingTaken.Add(citizen);", ad0, StringComparison.Ordinal) > ad0 &&
                  d.Contains("NoteOutingAdopted(r.Citizen);") && c.Contains("NoteOutingAdopted(citizen);") && Count(o + d + c, "NoteOutingAdopted(") == 3,
                  "OT-R75SRC", "both adoptions (line riders, ski carriers) mark the citizen taken today");
            Check(p.Contains("!m_OutingTaken.Contains(citizen) &&"), "OT-R75SRC", "a family member taken today is no outing member (the family walks on)");
            int sch = g.IndexOf("private bool Schedule(bool leisureTick)", StringComparison.Ordinal);
            int cp = g.IndexOf("m_RiderSys.CopyDayCustody(m_Custody);", sch, StringComparison.Ordinal);
            int lt = g.IndexOf("if (leisureTick)", sch, StringComparison.Ordinal);
            Check(sch > 0 && cp > sch && cp < lt && g.Contains("m_RiderSys.CopyOutingAdopted(m_OutingAdopted);") && g.Contains("Custody = m_Custody,") &&
                  g.Contains("OutingAdopted = m_OutingAdopted,"), "OT-R75SRC", "the meeting scan gets the custody view every tick and the adopted set");
            Check(g.Contains("int how = SkiOutingRules.PartyArrival(") && g.Contains("Guests [outings] day {m_DayKey}:"), "OT-R75SRC",
                  "the meeting scan uses the rule; one day line with the arrival paths");
            int fg = s.IndexOf("private void Forget()", StringComparison.Ordinal);
            Check(fg > 0 && s.IndexOf("m_Snaps = 0;", fg, StringComparison.Ordinal) > fg && s.Contains("if (++m_Snaps == 1)"), "OT-R75SRC",
                  "the first meeting snapshot line prints once per load (the counter resets in Forget)");
            Check(o.Contains("SkiOutingRules.PlaceEnds(place)") && o.Contains("return SkiOutingRules.PlaceOf(") && o.Contains("LogOutingsAtMidnight(now, inCustody);"),
                  "OT-R75SRC", "the watch uses the place rule; a rider left at the day roll is named");
        }

        // OT-14 (r78): the r77 check had 41 overdue outings on the ON day (23 after the reload, 26 and 29 on days 2 and 3), every WARN "still
        // on its way" with a creature that targets the lodge. Two causes the old rule could not tell apart: (a) a creature that arrived on
        // a lodge's hangaround spot keeps standing outside with Arrived set and the citizen's CurrentBuilding at the lodge
        // (ResidentAISystem.ReachTarget, 1.7.0f1 :2372-2433); (b) an outing released at a run's end or a far base walks for hours at
        // vanilla's pace (about 300 m per game hour), so 2 game hours flagged a normal walk.
        private static void OverdueR78()
        {
            Check((int)OutingPlace.AtLodge == 5 && (int)OutingPlace.Limbo == 4, "OT-14", "AtLodge appended after Limbo (the r75 values stay)");
            Check(O.PlaceOf(true, false, false, true, true, true) == OutingPlace.AtLodge, "OT-14", "(a) arrived and standing outside its lodge: AtLodge");
            Check(O.PlaceEnds(OutingPlace.AtLodge), "OT-14", "AtLodge ends the watch (finished, never overdue)");
            Check(O.PlaceOf(true, false, false, true, true, false) == OutingPlace.OnWay && O.PlaceOf(true, false, false, true, true) == OutingPlace.OnWay,
                  "OT-14", "not arrived yet: still on its way (the five-argument form is the r75 rule)");
            Check(O.PlaceOf(false, false, false, true, true, true) == OutingPlace.Gone && O.PlaceOf(true, false, false, false, false, true) == OutingPlace.Limbo,
                  "OT-14", "gone wins; no creature: the arrived read does not apply");
            Check(O.PlaceOf(true, true, true, false, false, false) == OutingPlace.InLodge, "OT-14", "inside the lodge (no creature) stays InLodge");
            // (b) the allowance: 2 game hours plus WalkDetour x the straight distance at vanilla's pace
            long two = (long)Math.Floor(O.OverdueHours * SkiDayRules.FramesPerHour);
            Check(O.OverdueFrames(0f) == two && O.OverdueFrames(-1f) == two && O.OverdueFrames(float.NaN) == two && O.OverdueFrames(float.PositiveInfinity) == two,
                  "OT-14", "no distance, unknown or bad: the r75 allowance");
            uint at = 5_000_000u;
            Check(O.Overdue(at + (uint)two, at) == O.Overdue(at + (uint)two, at, 0f) && !O.Overdue(at + (uint)two - 1u, at, 0f), "OT-14", "the old form is distance 0");
            double perHourM = O.WalkMps / O.FramesPerSecond * SkiDayRules.FramesPerHour;
            Check(Math.Abs(perHourM - 304.0) < 1.0, "OT-14", $"vanilla's pace: {perHourM:F0} m per game hour");
            // the r77 release spots: at the lodge (~30 m), Lift 4's base 1259 m from the nearest lodge, a run's end 800 m out
            foreach (float d in new[] { 30f, 400f, 800f, 1259f, 2000f })
            {
                long walk = (long)Math.Ceiling(d * O.WalkDetour / O.WalkMps * O.FramesPerSecond);
                Check(O.OverdueFrames(d) == two + walk, "OT-14", $"{d:F0} m: 2 h + {walk / SkiDayRules.FramesPerHour:F2} h of walk");
                // a walker on a path 1.3x the straight line at vanilla's pace plus a half-hour wait at a crossing: never overdue
                uint arrives = at + (uint)Math.Ceiling(d * 1.3f / O.WalkMps * O.FramesPerSecond + 0.5 * SkiDayRules.FramesPerHour);
                Check(!O.Overdue(arrives, at, d), "OT-14", $"{d:F0} m: a normal walk ({(arrives - at) / SkiDayRules.FramesPerHour:F2} h) is not overdue");
            }
            Check(O.Overdue(at + (uint)(O.OverdueFrames(1259f)), at, 1259f) && !O.Overdue(at + (uint)(O.OverdueFrames(1259f) - 1), at, 1259f), "OT-14",
                  "the edge at 1259 m");
            Check(O.OverdueHoursFor(1259f) > 5.5 && O.OverdueHoursFor(1259f) < 9.0, "OT-14", $"1259 m: {O.OverdueHoursFor(1259f):F1} game hours allowed (r77: 2)");
            // the r77 ON day replayed with the new rules: 534 released, 460 at their lodge, 74 elsewhere. The released-at-lodge outings that
            // stood on a hangaround spot finish as AtLodge; the far ones walk 1.3x the straight line and arrive within their allowance.
            int overdue = 0;
            for (int i = 0; i < 534; i++)
            {
                bool far = i >= 460;
                float dist = far ? 300f + (i - 460) * 13f : 30f;   // up to ~1.26 km out
                uint arrives = at + (uint)Math.Ceiling(dist * 1.3f / O.WalkMps * O.FramesPerSecond);
                uint check = at + (uint)(2.2 * SkiDayRules.FramesPerHour) + (uint)(far ? 3 * SkiDayRules.FramesPerHour : 0);
                bool arrived = check >= arrives;
                OutingPlace place = O.PlaceOf(true, false, false, true, true, arrived);   // standing outside after arriving (the meeting waits)
                if (!O.PlaceEnds(place) && O.Overdue(check, at, dist))
                    overdue++;
            }
            Check(overdue == 0, "OT-14", $"the r77 day with the r78 rules: {overdue} overdue of 534 releases (r77: 41)");
            // the pace is the lift day's (ResortBatch does not compile SkiLiftDayRules: the text is pinned)
            string ld = Path.Combine(SystemsDir, "SkiLiftDayRules.cs");
            if (Check(File.Exists(ld), "OT-14", ld + " missing"))
            {
                string t = File.ReadAllText(ld);
                Check(t.Contains("public const float WalkMps = 1.67f;") && O.WalkMps == 1.67f && O.FramesPerSecond == 60f, "OT-14",
                      "WalkMps equals SkiLiftDayRules.WalkMps (1.67 m per 60 frames)");
            }
        }

        // OT-15 (r78): the r77 check's ON income was 2.4 % under OFF (173,779 vs 178,082). An outing party counted at the lift intake (ON)
        // must buy as one counted inside the lodge (OFF): one GuestArrival for both paths, built from the meeting, never from the path.
        private static void ParityR78()
        {
            string guests = Path.Combine(SystemsDir, "SkiGuestCounterSystem.cs"), tk = Path.Combine(SystemsDir, "SkiLiftTicketSystem.cs");
            if (!Check(File.Exists(guests) && File.Exists(tk), "OT-15", "sources missing (run from the repo root)"))
                return;
            string g = File.ReadAllText(guests), t = File.ReadAllText(tk);
            int j0 = g.IndexOf("private struct MeetingScanJob : IJob", StringComparison.Ordinal);
            int j1 = j0 > 0 ? g.IndexOf("private struct ", j0 + 10, StringComparison.Ordinal) : -1;
            string job = j0 > 0 ? g.Substring(j0, (j1 > j0 ? j1 : g.Length) - j0) : "";
            int a0 = job.IndexOf("Arrivals.Add(new GuestArrival", StringComparison.Ordinal);
            int a1 = a0 >= 0 ? job.IndexOf("});", a0, StringComparison.Ordinal) : -1;
            string add = a0 >= 0 && a1 > a0 ? job.Substring(a0, a1 - a0) : "";
            Check(Count(job, "Arrivals.Add(new GuestArrival") == 1 && add.Length > 0, "OT-15", "one arrival record for the intake and the lodge paths");
            Check(add.Contains("Building = m.m_Target,") && add.Contains("People = people,") && add.Contains("Tourist = true,") &&
                  add.Contains("OnLeisure = false,") && add.Contains("Citizen = Entity.Null,") && !add.Contains("traveling"), "OT-15",
                  "its fields come from the meeting and the party, never from the path (Traveling at the intake or Attending inside)");
            Check(t.Contains("Outing = (byte)(a.Tourist && !a.OnLeisure ? 1 : 0),") && !t.Contains("a.Traveling"), "OT-15",
                  "the ticket request reads no path: tickets, passes, lessons and the lodge spend take the same rolls on both paths");
            // the people counted: the same rule on both paths (SkiMoneyRules.OutingPeople over the day set), so the money rolls see the
            // same party: an intake and a lodge arrival of 3 people count 3, and a second sighting the same day counts 0
            Check(SkiMoneyRules.OutingPeople(3, 0, 0, out bool _) == 3 && SkiMoneyRules.OutingPeople(3, 3, SkiMoneyRules.GuestDayOuting, out bool _) == 0,
                  "OT-15", "the party's people: 3 at its first count, 0 at a second");
        }

        // OT-R78SRC
        private static void SourcesR78()
        {
            string outs = Path.Combine(SystemsDir, "SkiRiderSystem.Outings.cs"), core = Path.Combine(SystemsDir, "SkiRiderSystem.cs");
            if (!Check(File.Exists(outs) && File.Exists(core), "OT-R78SRC", "sources missing (run from the repo root)"))
                return;
            string o = File.ReadAllText(outs), c = File.ReadAllText(core);
            Check(c.Contains("NoteOutingRelease(r, spotHost, world.m_Position);") && o.Contains("DistM = LodgeDistance(r.Lodge, at), From = at,"), "OT-R78SRC",
                  "the release spot and its distance to the lodge go into the watch");
            Check(o.Contains("SkiOutingRules.Overdue(now, w.ReleasedAt, w.DistM)") && !o.Contains("SkiOutingRules.Overdue(now, w.ReleasedAt)"), "OT-R78SRC",
                  "the watch judges the walk");
            Check(o.Contains("(res.m_Flags & ResidentFlags.Arrived) != 0 && em.TryGetComponent(citizen, out CurrentBuilding at) && at.m_CurrentBuilding == lodge") &&
                  o.Contains("return SkiOutingRules.PlaceOf(true, false, false, true, toLodge, arrived);") && o.Contains("m_OutingDay.FinishedAtLodge++;"),
                  "OT-R78SRC", "the arrived read (Arrived + CurrentBuilding at the lodge) and its count");
            Check(o.Contains("{WalkText(citizen, w)}; {PartyText(citizen, w)}") && o.Contains("allowed {SkiOutingRules.OverdueHoursFor(w.DistM):F1} game hours"),
                  "OT-R78SRC", "the WARN names the distance, the allowance, the creature's flags and path, and the party");
        }
    }
}
