// LodgeSupplyRule and the job carrier. Test groups:
// - LS1-LS3: the catalog rows and the W4 round trip
// - LS4-LS9: the chain walk over real RunLinks
// - LS10: the hold
// - LS11-LS13: the switch's decisions and the per-building road test
// - LS15-LS18: the "not connected" icon and the vanilla icons it stands in for. LS14: an off-grid lodge loses its power consumer (else its windows stay dark), the three prefabs carry OptionalElectricity
// - LC1-LC6: the carrier rule (b1). LC7: the SignNoRoad row
// - LG1-LG8: how much a cat track lacks. LB1-LB5: the base areas (BaseLinkRules) at both ends of the chain
// - LN1-LN12: the same-tier lodge numbers and the custom name shown instead (LodgeNumberRule).

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace BuildingBatch
{
    internal static class LodgeSupplyTests
    {
        private const int AreaA = 0, AreaB = 1;

        /// <summary>A 4 m wide east-west strip from x0 to x1 at depth z: a stand-in track outline.</summary>
        private static float2[] Strip(float x0, float x1, float z)
        {
            return new[] { new float2(x0, z - 2f), new float2(x1, z - 2f), new float2(x1, z + 2f), new float2(x0, z + 2f) };
        }

        /// <summary>A 16 x 16 m lot centered on (x, z): a stand-in lodge or depot ring.</summary>
        private static float2[] Lot(float x, float z)
        {
            return new[] { new float2(x - 8f, z - 8f), new float2(x + 8f, z - 8f), new float2(x + 8f, z + 8f), new float2(x - 8f, z + 8f) };
        }

        /// <summary>Tracks and other runs of one recompute, built as the attraction system does. One answer per lodge.</summary>
        private sealed class Scene
        {
            public readonly List<float2[]> Outlines = new List<float2[]>();
            public readonly List<int> Areas = new List<int>();
            public readonly List<bool> IsTrack = new List<bool>();
            public readonly List<float2[]> Roots = new List<float2[]>();
            public readonly List<int> RootAreas = new List<int>();
            public readonly List<BasePlace> RootPlaces = new List<BasePlace>();
            public BasePlace LodgePlace;
            private readonly LiftServedRule.RunLinks m_Links = new LiftServedRule.RunLinks();
            private readonly List<bool> m_Reached = new List<bool>();
            private readonly List<int> m_Stack = new List<int>();

            public Scene Track(float x0, float x1, float z, int area = AreaA)
            {
                Outlines.Add(Strip(x0, x1, z));
                Areas.Add(area);
                IsTrack.Add(true);
                return this;
            }

            public Scene Run(float x0, float x1, float z, int area = AreaA)
            {
                Outlines.Add(Strip(x0, x1, z));
                Areas.Add(area);
                IsTrack.Add(false);
                return this;
            }

            public Scene Root(float x, float z, int area = AreaA, BasePlace place = null)
            {
                RootPlaces.Add(place);
                Roots.Add(Lot(x, z));
                RootAreas.Add(area);
                return this;
            }

            public LodgeSupplyGap Gap(float x, float z, int area = AreaA)
            {
                Supplied(x, z, area);
                return LodgeSupplyRule.Gap(Lot(x, z), area, Outlines, Areas, IsTrack, m_Links, Roots, RootAreas, m_Reached, new List<bool>(), m_Stack, RootPlaces, LodgePlace);
            }

            public bool Supplied(float x, float z, int area = AreaA)
            {
                m_Links.Build(Outlines, Areas);
                LodgeSupplyRule.Reach(Outlines, Areas, IsTrack, m_Links, Roots, RootAreas, m_Reached, m_Stack, RootPlaces);
                return LodgeSupplyRule.Supplied(Lot(x, z), area, Outlines, Areas, m_Reached, LodgePlace);
            }
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // LS1: the rows. The three lodges with their own jobs are road-optional. The Hut and Summit keep needing neither.
            foreach (string id in new[] { "aFrame", "mid", "grand" })
            {
                LodgeDef def = Lodge(id);
                check(def.RoadRule == LodgeRoadRule.RoadOptional && def.Jobs > 0 && def.SignJobs == 0, "LS1", $"{id} is road-optional with its own jobs");
            }
            check(Lodge("hut").RoadRule == LodgeRoadRule.Mountain && Lodge("summit").RoadRule == LodgeRoadRule.Mountain, "LS1b", "Hut and Summit stay Mountain");
            check(SkiCatalog.SchoolByPrefab("SkiSchool").RoadRule == LodgeRoadRule.Base && SkiCatalog.Depots[0].RoadRule == LodgeRoadRule.Base, "LS1c",
                  "school and depot stay road buildings");
            check((byte)LodgeRoadRule.RoadOptional == 3 && (byte)LodgeRoadRule.None == 2, "LS1d", "the enum only appended");

            // LS2-LS3: W4 writes every road-optional row and hands back the game's value for the Editor.
            const uint requireRoad = 1u, requireAccess = 16u, other = 64u;
            check(LodgeSupplyRule.WritesRoadFlags(LodgeRoadRule.RoadOptional) && LodgeSupplyRule.WritesRoadFlags(LodgeRoadRule.Mountain) &&
                  LodgeSupplyRule.WritesRoadFlags(LodgeRoadRule.None) && !LodgeSupplyRule.WritesRoadFlags(LodgeRoadRule.Base), "LS2", "W4 skips only Base rows");
            uint game = requireRoad | requireAccess | other;
            uint written = LodgeSupplyRule.ClearRoadFlags(game, requireAccess, requireRoad);
            check(written == other, "LS2b", $"both flags go, the rest stays (0x{written:X})");
            bool back = LodgeSupplyRule.TryRestoreRoadFlags(written, written, game, out uint restored);
            check(back && restored == game, "LS3", "Editor load: the game's flags come back");
            back = LodgeSupplyRule.TryRestoreRoadFlags(written | 128u, written, game, out restored);
            check(!back && restored == (written | 128u), "LS3b", "the prefab changed since the write: nothing restored");

            // LS4: the plain chain. Road lodge at x 0. Three tracks in a row. Off-road lodge at the far end.
            Scene s = new Scene().Root(0f, 0f).Track(20f, 200f, 0f).Track(210f, 400f, 0f).Track(410f, 600f, 0f);
            check(s.Supplied(620f, 0f), "LS4", "three tracks in a row carry the chain to a lodge at the far end");
            check(!s.Supplied(1000f, 0f), "LS4b", "the same chain, a lodge 400 m beyond its end: no supply");

            // LS5: the depot root is the same root. The rule never asks which kind it is.
            s = new Scene().Root(0f, 500f).Track(20f, 200f, 500f);
            check(s.Supplied(220f, 500f), "LS5", "a depot (or road lodge) root supplies through one track");

            // LS6: no chain.
            s = new Scene().Track(20f, 200f, 0f);
            check(!s.Supplied(220f, 0f), "LS6", "a track with no root supplies nothing");
            s = new Scene().Root(0f, 0f);
            // LG: the gap of a cat track that stops short (Lot = 16 x 16 m, Strip ends at x0 / x1)
            var g = new Scene().Track(100f, 200f, 0f).Root(38f, 0f).Root(-300f, 0f).Gap(220f, 0f);
            check(g.Kind == LodgeSupplyGapKind.ToRoot && g.Root == 0 && Math.Abs(g.Meters - 29f) < 0.01f, "LG1", $"the track ends 54 m from the nearest road lodge, 29 m too short ({g.Kind}, {g.Meters:0.0} m)");
            g = new Scene().Track(100f, 200f, 0f).Track(0f, 60f, 0f).Root(-16f, 0f).Gap(220f, 0f);
            check(g.Kind == LodgeSupplyGapKind.ToLinkedTrack && Math.Abs(g.Meters - 15f) < 0.01f, "LG2", $"the track ends 40 m from a linked track, 15 m too short ({g.Kind}, {g.Meters:0.0} m)");
            g = new Scene().Track(0f, 100f, 0f).Root(-16f, 0f).Gap(168f, 0f);
            check(g.Kind == LodgeSupplyGapKind.ToLodge && Math.Abs(g.Meters - 35f) < 0.01f, "LG3", $"a linked track ends 60 m from the lodge, 35 m too short ({g.Kind}, {g.Meters:0.0} m)");
            check(new Scene().Track(0f, 100f, 0f).Root(-16f, 0f).Gap(600f, 0f).Kind == LodgeSupplyGapKind.None &&
                  new Scene().Root(0f, 0f).Gap(300f, 0f).Kind == LodgeSupplyGapKind.None, "LG4", "a far linked track, or no track: no gap to name");
            check(new Scene().Track(0f, 200f, 0f).Root(-16f, 0f).Gap(220f, 0f).Kind == LodgeSupplyGapKind.None, "LG5", "a supplied lodge has no gap");
            check(new Scene().Track(100f, 200f, 0f).Root(38f, 0f, AreaB).Gap(220f, 0f).Kind == LodgeSupplyGapKind.None, "LG6", "a road lodge of another ski area is no target");
            check(new Scene().Run(30f, 100f, 0f).Track(100f, 200f, 0f).Root(0f, 0f).Gap(220f, 0f).Kind == LodgeSupplyGapKind.ToRoot, "LG7", "a ski trail between does not close the gap");
            check(!s.Supplied(16f, 0f), "LS6b", "a road lodge next door with no track: no supply (the chain is the track)");

            // LS7: the 25 m contact, measured from the lot, not the center, on both ends.
            s = new Scene().Root(0f, 0f).Track(32f, 200f, 0f);   // root lot edge x 8, track starts 32: 24 m
            check(s.Supplied(233f, 0f), "LS7", "24 m at the root, 25 m at the lodge (lot edge 225): linked");
            check(!s.Supplied(234f, 0f), "LS7b", "26 m at the lodge: not linked");
            s = new Scene().Root(0f, 0f).Track(34f, 200f, 0f);   // 26 m from the root's lot
            check(!s.Supplied(210f, 0f), "LS7c", "26 m at the root: not linked");

            // LS8: a chain is over tracks only: a ski run between two tracks does not carry it.
            s = new Scene().Root(0f, 0f).Track(20f, 100f, 0f).Run(110f, 300f, 0f).Track(310f, 400f, 0f);
            check(!s.Supplied(420f, 0f), "LS8", "a run in the gap breaks the chain");
            check(s.Supplied(90f, 30f), "LS8b", "the first track still supplies a lodge beside it (20 m)");

            // LS9: links stay in one ski area, and a root of another area is no root here.
            s = new Scene().Root(0f, 0f, AreaB).Track(20f, 200f, 0f);
            check(!s.Supplied(220f, 0f), "LS9", "a root of another area does not reach this area's track");
            s = new Scene().Root(0f, 0f).Track(20f, 100f, 0f).Track(110f, 200f, 0f, AreaB);
            check(!s.Supplied(220f, 0f, AreaB), "LS9b", "the chain does not cross into another area");

            // LS10: the hold.
            var st = default(LodgeSupplyState);
            check(!LodgeSupplyRule.Step(ref st, false, 100u, false) && st.Known && !st.Losing, "LS10", "first read, saved on the grid, no chain: unsupplied");
            check(LodgeSupplyRule.Step(ref st, true, 200u, false), "LS10b", "a chain appears: supplied at once");
            check(LodgeSupplyRule.Step(ref st, false, 300u, false) && st.Losing, "LS10c", "the link goes (a section redo starts): still supplied");
            check(LodgeSupplyRule.Step(ref st, false, 300u + LodgeSupplyRule.HoldFrames - 1u, false), "LS10d", "held for HoldFrames - 1");
            check(LodgeSupplyRule.Step(ref st, true, 300u + LodgeSupplyRule.HoldFrames - 1u, false) && !st.Losing, "LS10e", "the redrawn section ends the streak");
            LodgeSupplyRule.Step(ref st, false, 20000u, false);
            check(LodgeSupplyRule.Step(ref st, false, 20000u + LodgeSupplyRule.HoldFrames - 1u, false), "LS10f", "a new streak starts its own clock");
            check(!LodgeSupplyRule.Step(ref st, false, 20000u + LodgeSupplyRule.HoldFrames, false) && !st.Losing, "LS10g", "a real removal lapses at HoldFrames");
            st = default;
            check(LodgeSupplyRule.Step(ref st, false, 500u, true) && st.Losing, "LS10h", "a save with the utilities off and no chain read yet does not flip at load");
            st = default;
            LodgeSupplyRule.Step(ref st, true, uint.MaxValue - 5u, false);
            LodgeSupplyRule.Step(ref st, false, uint.MaxValue - 5u, false);
            check(LodgeSupplyRule.Step(ref st, false, 100u, false), "LS10i", "the frame counter wraps inside the hold: still held");
            check(!LodgeSupplyRule.Step(ref st, false, LodgeSupplyRule.HoldFrames, false), "LS10j", "and lapses on time across the wrap");
            st = default;
            LodgeSupplyRule.Step(ref st, true, 10u, false);
            LodgeSupplyRule.AtRoad(ref st);
            check(!st.Supplied && !LodgeSupplyRule.Step(ref st, false, 11u, false), "LS10k", "at a road no hold survives: a road lost later reads the raw answer alone");

            // LS11: the three modes.
            check(LodgeSupplyRule.ModeOf(true, true) == LodgeSupplyMode.Road && LodgeSupplyRule.ModeOf(true, false) == LodgeSupplyMode.Road &&
                  LodgeSupplyRule.ModeOf(false, true) == LodgeSupplyMode.OffGrid && LodgeSupplyRule.ModeOf(false, false) == LodgeSupplyMode.Unsupplied, "LS11",
                  "a road wins; no road: the chain decides");

            // LS12: the Updated tag: limit 5 (destroyed, abandoned), never at OffGrid, never every frame.
            check(LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Road, true, false, -1) && LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Unsupplied, true, false, -1), "LS12",
                  "a missing consumer is tagged back on both grid modes");
            check(!LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Road, false, false, -1) && !LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, false, -1) &&
                  !LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Road, true, true, -1), "LS12b", "nothing missing, off-grid, or destroyed / abandoned: no tag");
            check(!LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Road, true, false, 1) && LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.Road, true, false, LodgeSupplyRule.RetagUpdates), "LS12c",
                  "still missing after a tag (a prefab without that consumer): retried at intervals, not every frame");
            check(LodgeSupplyRule.AddsMailAndCrime(LodgeSupplyMode.Road) && !LodgeSupplyRule.AddsMailAndCrime(LodgeSupplyMode.Unsupplied) && !LodgeSupplyRule.AddsMailAndCrime(LodgeSupplyMode.OffGrid), "LS12d",
                  "mail and crime at a road only");

            // LS13: the per-building road test, row by row.
            var opt = LodgeRoadRule.RoadOptional;
            check(!LodgeSupplyRule.NoRoadNeeded(opt, true, false) && !LodgeSupplyRule.NoRoadNeeded(opt, true, true), "LS13", "at a road: needs it (a ski-day target)");
            check(LodgeSupplyRule.NoRoadNeeded(opt, false, true), "LS13b", "off-road on a chain: passes, never a target");
            check(!LodgeSupplyRule.NoRoadNeeded(opt, false, false), "LS13c", "off-road, no chain: rejected as before");
            check(LodgeSupplyRule.NoRoadNeeded(LodgeRoadRule.Mountain, false, false) && LodgeSupplyRule.NoRoadNeeded(LodgeRoadRule.Mountain, true, false) &&
                  !LodgeSupplyRule.NoRoadNeeded(LodgeRoadRule.Base, false, true), "LS13d", "Mountain never needs it, even at a road; Base always does");
            check(LodgeSupplyRule.IsRoadLodge(opt, true) && !LodgeSupplyRule.IsRoadLodge(opt, false) && !LodgeSupplyRule.IsRoadLodge(LodgeRoadRule.Mountain, true), "LS13e",
                  "parking and chain roots: a road lodge only, and a Hut at a road is none");
            check(LodgeSupplyRule.CountsAsNoRoad(opt, false, false) && !LodgeSupplyRule.CountsAsNoRoad(opt, false, true) && !LodgeSupplyRule.CountsAsNoRoad(opt, true, false) &&
                  !LodgeSupplyRule.CountsAsNoRoad(LodgeRoadRule.Mountain, false, false), "LS13f", "the hub row: only off-road with no chain");
            check(LodgeSupplyRule.JobsLeave(opt, false, true) && !LodgeSupplyRule.JobsLeave(opt, true, true) && !LodgeSupplyRule.JobsLeave(opt, false, false) &&
                  !LodgeSupplyRule.JobsLeave(LodgeRoadRule.Mountain, false, true), "LS13g", "own jobs leave only an off-road lodge on a chain");

            // LS14: with a power consumer and no power line the game keeps every window dark, so an off-grid lodge has none.
            check(!LodgeSupplyRule.KeepsElectricity(true) && !LodgeSupplyRule.KeepsElectricity(false), "LS14",
                  "an off-grid lodge keeps no power consumer, so its windows light at night");
            check(LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, false, -1, true) && !LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, false, -1, false) &&
                  !LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, false, false, -1, true) && !LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, true, -1, true), "LS14b",
                  "an old save's off-grid lodge that lost its power consumer is tagged back, only with the flag, and never destroyed or abandoned");
            check(!LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, false, 1, true) &&
                  LodgeSupplyRule.ShouldTagUpdated(LodgeSupplyMode.OffGrid, true, false, LodgeSupplyRule.RetagUpdates, true), "LS14c", "the power re-tag is limited like the others");
            {
                // The three road-optional prefabs carry the component, the Hut and the Summit do not (their power is 0 already).
                foreach (string n in new[] { "SkiAFrameDayLodge", "SkiLodgeMid", "SkiLodgeGrand" })
                {
                    string text = File.ReadAllText(Path.Combine("gamedata-mirror", "ImportedData", n, n + ".Prefab"));
                    check(CountOf(text, "Game.Prefabs.OptionalElectricity, Game") == 1, "LS14d", n + " carries exactly one OptionalElectricity component");
                }
                foreach (string n in new[] { "SkiLodgeHut", "SkiLodgeSummit" })
                {
                    string text = File.ReadAllText(Path.Combine("gamedata-mirror", "ImportedData", n, n + ".Prefab"));
                    check(CountOf(text, "OptionalElectricity") == 0, "LS14e", n + " does not (no power use, no consumer to keep)");
                }
            }

            // LS15: our icon only off-road with no chain. A lodge at a road keeps the game's, with power or without.
            check(LodgeSupplyRule.ReplacesUtilityIcons(LodgeSupplyRule.ModeOf(false, false)) && !LodgeSupplyRule.ReplacesUtilityIcons(LodgeSupplyRule.ModeOf(true, false)) &&
                  !LodgeSupplyRule.ReplacesUtilityIcons(LodgeSupplyRule.ModeOf(false, true)) && !LodgeSupplyRule.ReplacesUtilityIcons(LodgeSupplyRule.ModeOf(true, true)),
                  "LS15", "the icon stands in only for an off-road lodge with no chain");

            // LS16: a road arrives. The game adds an icon only on a flip, so each warning that still stands is raised again, and no other.
            const int alert = 2;
            const float maxPollution = 0.1f;
            var dry = new LodgeUtilityState { NoElectricity = true, FreshCooldown = 255, SewageCooldown = alert, GarbagePiledUp = true };
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, true, dry, alert, maxPollution) ==
                  (LodgeUtilityIcons.NoElectricity | LodgeUtilityIcons.Water | LodgeUtilityIcons.Sewage | LodgeUtilityIcons.Garbage), "LS16", "at a road with nothing on it: power, water, sewage, garbage back");
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, true, new LodgeUtilityState { FreshCooldown = alert - 1 }, alert, maxPollution) == LodgeUtilityIcons.None,
                  "LS16b", "below the alert the game itself raises it later: none from us");
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, true, new LodgeUtilityState { Pollution = 0.2f, BuildingBottleneck = true }, alert, maxPollution) ==
                  (LodgeUtilityIcons.DirtyWater | LodgeUtilityIcons.BuildingBottleneck), "LS16c", "dirty water and bottleneck");
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, false, dry, alert, maxPollution) == LodgeUtilityIcons.None, "LS16d",
                  "our icon was never there (a road lodge from an old save): the game's icons are untouched");

            // LS16e: missing workers come back at a road. Not on a chain (the jobs move to the road lodge), and not while it is not connected.
            var empty = new LodgeUtilityState { Workers = true, EducatedWorkers = true };
            const LodgeUtilityIcons both = LodgeUtilityIcons.Workers | LodgeUtilityIcons.EducatedWorkers;
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, true, empty, alert, maxPollution) == both &&
                  LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.OffGrid, true, empty, alert, maxPollution) == LodgeUtilityIcons.None &&
                  LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Unsupplied, true, empty, alert, maxPollution) == LodgeUtilityIcons.None &&
                  LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Road, false, empty, alert, maxPollution) == LodgeUtilityIcons.None, "LS16e", "the missing-worker icons come back only at a road");

            // LS17: on a chain the consumers go, and while not connected nothing comes back.
            check(LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.OffGrid, true, dry, alert, maxPollution) == LodgeUtilityIcons.None &&
                  LodgeSupplyRule.IconsToRestore(LodgeSupplyMode.Unsupplied, true, dry, alert, maxPollution) == LodgeUtilityIcons.None, "LS17", "no icon back on a chain or without a supply");

            // LS18: a dispatch frame in (last, now], against a frame by frame count, over several speeds and the counter's wrap.
            bool same = true;
            foreach (uint start in new[] { 0u, 1000u, uint.MaxValue - 700u })
            {
                foreach (uint step in new[] { 0u, 1u, 3u, 8u, 63u, 64u, 128u, 200u })
                {
                    uint last = start;
                    for (int k = 0; k < 400; k++)
                    {
                        uint now = unchecked(last + step);
                        bool hit = false;
                        for (uint s1 = 1; s1 <= step; s1++)
                        {
                            uint f = unchecked(last + s1) & 127u;
                            hit |= f == LodgeSupplyRule.DispatchWaterOffset || f == LodgeSupplyRule.DispatchElectricityOffset;
                        }
                        same &= hit == LodgeSupplyRule.DispatchRan(last, now);
                        last = now;
                    }
                }
            }
            check(same, "LS18", "DispatchRan sees every water and electricity dispatch frame, and no other");

            // LC1: the pick: nearest to the sign, ties by entity.
            EntityRef a = new EntityRef(10, 1), b = new EntityRef(20, 1);
            check(MountainJobsRules.BetterCarrier(100f, a, float.PositiveInfinity, EntityRef.Null), "LC1", "the first candidate wins over none");
            check(MountainJobsRules.BetterCarrier(90f, b, 100f, a) && !MountainJobsRules.BetterCarrier(110f, b, 100f, a), "LC1b", "the nearer lodge wins");
            check(!MountainJobsRules.BetterCarrier(100f, b, 100f, a) && MountainJobsRules.BetterCarrier(100f, a, 100f, b), "LC1c", "a tie goes to the lower entity, so it is stable");

            // LC2: the one writer's sum.
            check(MountainJobsRules.CarrierTarget(12, 14) == 26, "LC2", "Chalet 12 + carried 14 = 26");
            check(MountainJobsRules.CarrierTarget(OffSeasonRules.Target(12, true, true), OffSeasonRules.HalfJobs(4) + OffSeasonRules.HalfJobs(8) + 2) == 6 + 2 + 4 + 2, "LC2b",
                  "off-season: own and lodge rows halved, patrol full");
            check(MountainJobsRules.CarrierTarget(-3, -1) == 0 && MountainJobsRules.CarrierTarget(0, 12) == 12, "LC2c", "a negative reads 0; a lodge with own 0 still carries");

            // LC3: an off-road lodge's jobs through the sign path: same row arithmetic.
            check(MountainJobsRules.SignJobsFor(Lodge("mid").Jobs, false, true, false) == 8 && MountainJobsRules.SignJobsFor(Lodge("mid").Jobs, true, true, false) == 0 &&
                  MountainJobsRules.SignJobsFor(Lodge("grand").Jobs, false, true, true) == 8, "LC3", "moved Chalet 8, Inactive 0, moved Grand off-season 8");

            // LC4: the totals. However the jobs are arranged, the area's workplaces do not change.
            int hut = Lodge("hut").SignJobs, summit = Lodge("summit").SignJobs, mid = Lodge("mid").Jobs, aFrame = Lodge("aFrame").Jobs, grand = Lodge("grand").Jobs;
            int signOnly = hut + summit;                                                  // sign carries, no lodge at a road
            int onLodge = MountainJobsRules.CarrierTarget(mid, hut + summit);             // Chalet at a road carries
            check(onLodge == signOnly + mid, "LC4", $"Hut + Summit move from the sign to a Chalet at a road: {onLodge} = {signOnly} + {mid}");
            int offRoad = MountainJobsRules.CarrierTarget(mid, grand + hut);              // Grand off-road on a chain, Chalet carries
            check(offRoad + 0 == mid + grand + hut, "LC4b", $"an off-road Grand's 16 move too: {offRoad}");
            check(MountainJobsRules.SignJobsFor(aFrame, false, true, false) == 4, "LC4c", "an off-road A-frame hands over its 4");

            // LC5: the off-road lodge's WorkProvider: gone only once the game's tick has laid the staff off, back when its jobs return.
            check(!MountainJobsRules.CanDropProvider(true, 12, 12), "LC5", "jobs just left: first to 0 workplaces");
            check(!MountainJobsRules.CanDropProvider(true, 0, 3), "LC5b", "0 workplaces, staff still listed: wait for the tick (no orphaned Worker rows)");
            check(MountainJobsRules.CanDropProvider(true, 0, 0), "LC5c", "0 workplaces, no staff: the component goes");
            check(!MountainJobsRules.CanDropProvider(false, 0, 0), "LC5d", "a lodge at a road off-season at 0 keeps it");
            check(!MountainJobsRules.CanDropProvider(true, 0, 0, 12), "LC5e", "rows one poll old, the read still offered 12 workplaces: write 0 first (a hire may be in flight)");
            check(MountainJobsRules.CanDropProvider(true, 0, 0, 0), "LC5f", "the read showed 0 workplaces and 0 staff: the component goes");
            check(!MountainJobsRules.CanDropProvider(true, 0, 1, 0), "LC5g", "0 read workplaces, staff still listed: wait");

            // LC6: a depot-only chain has no lodge carrier, so the off-road lodge's jobs stay on the sign (the sum rule keys by sign).
            var rows = new Dictionary<EntityRef, int>();
            MountainJobsRules.SumBySign(new[] { new EntityRef(1, 1) }, new[] { mid }, new[] { true }, rows);
            check(rows[new EntityRef(1, 1)] == 8, "LC6", "no carrier lodge: an off-road Chalet's 8 on the sign");
            // LB: the base areas. The Chalet case: the track ends 66 m from the road lodge's lot, inside its base's outline.
            BasePlace Base(params float[] xz)
            {
                var centers = new float2[xz.Length / 2];
                for (int i = 0; i < centers.Length; i++)
                    centers[i] = new float2(xz[2 * i], xz[2 * i + 1]);
                return BasePlace.Of(centers);
            }
            Scene lb = new Scene().Track(74f, 400f, 0f).Root(0f, 0f);
            check(!lb.Supplied(420f, 0f), "LB1", "66 m from the lot, no base known: not reached");
            lb = new Scene().Track(74f, 400f, 0f).Root(0f, 0f, AreaA, Base(0f, 0f));
            check(lb.Supplied(420f, 0f), "LB1", "the same track in the road lodge's base: reached");
            check(!lb.Supplied(420f, 0f, AreaB), "LB1", "a lodge of the ski area next door is not supplied");
            lb = new Scene().Track(74f, 400f, 0f, AreaB).Root(0f, 0f, AreaA, Base(0f, 0f));
            check(!lb.Supplied(420f, 0f, AreaB), "LB1", "a track of the ski area next door is not reached through the base");
            // the lodge's end: 100 m past the track's end, in its own base
            lb = new Scene().Track(20f, 400f, 0f).Root(0f, 0f);
            check(!lb.Supplied(500f, 0f), "LB2", "92 m from the lodge's lot, no base known: not supplied");
            lb.LodgePlace = Base(500f, 0f);
            check(lb.Supplied(500f, 0f), "LB2", "the track enters the lodge's base: supplied");
            lb.LodgePlace = Base(900f, 0f, 700f, 0f, 510f, 0f);
            check(lb.Supplied(900f, 0f), "LB2", "the track enters the base at another member's end: supplied");
            check(!new Scene { LodgePlace = Base(0f, 0f, 40f, 0f) }.Root(0f, 0f, AreaA, Base(0f, 0f, 40f, 0f)).Supplied(40f, 0f), "LB3", "a shared base with no track supplies nothing");
            // the missing meters count to the outline, and that much more track links
            lb = new Scene().Track(160f, 400f, 0f).Root(0f, 0f, AreaA, Base(0f, 0f));
            g = lb.Gap(420f, 0f);
            check(g.Kind == LodgeSupplyGapKind.ToRoot && Math.Abs(g.Meters - 35f) < 1.1f, "LG8", $"the track ends 35 m short of the base's outline ({g.Kind}, {g.Meters:0.0} m)");
            float to = 160f - (float)Math.Ceiling(g.Meters);
            check(new Scene().Track(to, 400f, 0f).Root(0f, 0f, AreaA, Base(0f, 0f)).Supplied(420f, 0f), "LG8", "extended by the shown meters it links");
            // a ghost: its own circle, and a base it would join
            var strip = new[] { Strip(100f, 300f, 0f) };
            check(!LodgeSupplyRule.NearReached(Lot(0f, 0f), strip, new[] { true }) && LodgeSupplyRule.NearReached(Lot(0f, 0f), strip, new[] { true }, float2.zero, true) &&
                  !LodgeSupplyRule.NearReached(Lot(0f, 0f), strip, new[] { false }, float2.zero, true), "LB4", "a ghost's own circle takes a linked track 100 m away");
            var supplied = new[] { Base(300f, 0f) };
            check(LodgeSupplyRule.NearReached(Lot(60f, 0f), new float2[0][], new bool[0], new float2(60f, 0f), true, supplied) &&
                  !LodgeSupplyRule.NearReached(Lot(40f, 0f), new float2[0][], new bool[0], new float2(40f, 0f), true, supplied), "LB4", "a ghost within 250 m of a supplied base joins it");
            check(!BaseLinkRules.SameBase(0, 0) && !BaseLinkRules.SameBase(0, 3) && BaseLinkRules.SameBase(3, 3) && !BaseLinkRules.SameBase(3, 4) &&
                  !BaseLinkRules.Inside(null, float2.zero) && !BaseLinkRules.Enters(null, Lot(0f, 0f)) && !BaseLinkRules.Enters(Base(0f, 0f), null), "LB5", "no base, or none derived yet, links nothing");

            // LS (r257): a lodge being placed off-road, near a reached track, an unreached one or none.
            var lot = new[] { new float2(0, 0), new float2(20, 0), new float2(20, 20), new float2(0, 20) };
            var near = new[] { new float2(30, 0), new float2(60, 0), new float2(60, 5), new float2(30, 5) };
            var far = new[] { new float2(130, 0), new float2(160, 0), new float2(160, 5), new float2(130, 5) };
            check(LodgeSupplyRule.NearReached(lot, new[] { far, near }, new[] { true, true }) && !LodgeSupplyRule.NearReached(lot, new[] { far, near }, new[] { true, false }) &&
                  !LodgeSupplyRule.NearReached(lot, new float2[0][], new bool[0]), "LP1", "a lodge ghost is supplied only near a track whose chain reaches a root");

            // LC7: the SignNoRoad row only while the sign carries jobs.
            check(MountainJobsRules.SignCarriesJobs(true, 12, true, 0) && !MountainJobsRules.SignCarriesJobs(true, 0, true, 16), "LC7",
                  "once the split is known the target decides (a road lodge took the jobs: 0, staff still leaving)");
            check(MountainJobsRules.SignCarriesJobs(false, 0, true, 16) && !MountainJobsRules.SignCarriesJobs(false, 0, false, 0) &&
                  !MountainJobsRules.SignCarriesJobs(false, 0, true, 0), "LC7b", "before the first poll of a load: the saved workplaces");
            check(MountainJobsRules.SignNoRoadRow(true, true) && !MountainJobsRules.SignNoRoadRow(true, false) && !MountainJobsRules.SignNoRoadRow(false, true),
                  "LC7c", "no road and jobs: the row; no jobs or a road: none");

            Numbers(check);
        }

        /// <summary>LN1-LN12: LodgeNumberRule, the per-area same-tier numbers and the custom name.</summary>
        private static void Numbers(Func<bool, string, string, bool> check)
        {
            EntityRef signA = new EntityRef(1, 1), signB = new EntityRef(2, 1);
            const int chalet = 2, grand = 4;
            var writes = new List<LodgeNumberRule.Write>();
            var shown = new List<int>();
            LodgeNumberRule.Entry E(int lodge, EntityRef sign, int tier, int number = 0, EntityRef held = default(EntityRef)) =>
                new LodgeNumberRule.Entry { Lodge = new EntityRef(lodge, 1), Sign = sign, Tier = tier, Has = number > 0, HeldSign = held, Number = number };
            int NumberOf(int lodge) { foreach (LodgeNumberRule.Write w in writes) if (w.Lodge.Index == lodge) return w.Number; return 0; }

            // LN1: one Chalet: numbered 1, nothing shown.
            LodgeNumberRule.Assign(new[] { E(30, signA, chalet) }, writes, shown);
            check(writes.Count == 1 && NumberOf(30) == 1 && shown[0] == 0, "LN1", "a lone Chalet gets 1 and shows no number");

            // LN2: a second Chalet arrives: 2, both shown. The first keeps 1 (no write).
            LodgeNumberRule.Assign(new[] { E(30, signA, chalet, 1, signA), E(31, signA, chalet) }, writes, shown);
            check(writes.Count == 1 && NumberOf(31) == 2 && shown[0] == 1 && shown[1] == 2, "LN2", "the newcomer takes 2; Chalet 1 and Chalet 2 shown");

            // LN3: entity order does not decide a held number: a lower entity built later still gets the free number.
            LodgeNumberRule.Assign(new[] { E(40, signA, chalet, 1, signA), E(12, signA, chalet) }, writes, shown);
            check(NumberOf(12) == 2 && shown[0] == 1 && shown[1] == 2, "LN3", "held numbers stay; the new lower entity gets 2");

            // LN4: Chalet 1 bulldozed: Chalet 2 keeps 2. The next new Chalet takes the lowest free number, 1.
            LodgeNumberRule.Assign(new[] { E(31, signA, chalet, 2, signA), E(50, signA, chalet) }, writes, shown);
            check(writes.Count == 1 && NumberOf(50) == 1 && shown[0] == 2 && shown[1] == 1, "LN4", "2 is kept, the new one fills 1");
            LodgeNumberRule.Assign(new[] { E(31, signA, chalet, 2, signA) }, writes, shown);
            check(writes.Count == 0 && shown[0] == 0, "LN4b", "alone again: keeps 2, shows none");

            // LN5: tiers and areas are separate counters.
            LodgeNumberRule.Assign(new[] { E(30, signA, chalet, 1, signA), E(60, signA, grand), E(70, signB, chalet) }, writes, shown);
            check(NumberOf(60) == 1 && NumberOf(70) == 1 && shown[0] == 0 && shown[1] == 0 && shown[2] == 0, "LN5", "one per tier and area: all 1, none shown");

            // LN6: a relink to another area: numbered there again, lowest free.
            LodgeNumberRule.Assign(new[] { E(70, signB, chalet, 1, signB), E(31, signB, chalet, 2, signA) }, writes, shown);
            check(writes.Count == 1 && NumberOf(31) == 2 && writes[0].Sign == signB, "LN6", "Chalet 2 of area A joins area B: renumbered for B");
            LodgeNumberRule.Assign(new[] { E(31, signB, chalet, 3, signA) }, writes, shown);
            check(NumberOf(31) == 1, "LN6b", "alone in B: 1 there");

            // LN7: a clash (two lodges hold 1 in one area): the lower entity keeps it, the other takes the lowest free.
            LodgeNumberRule.Assign(new[] { E(31, signA, chalet, 1, signA), E(30, signA, chalet, 1, signA) }, writes, shown);
            check(writes.Count == 1 && NumberOf(31) == 2 && shown[1] == 1 && shown[0] == 2, "LN7", "30 keeps 1, 31 becomes 2");

            // LN8: an unlinked lodge gets none and keeps a held number. A stable input writes nothing.
            LodgeNumberRule.Assign(new[] { E(31, EntityRef.Null, chalet, 2, signA) }, writes, shown);
            check(writes.Count == 0 && shown[0] == 0, "LN8", "not linked: no write, no number shown");
            LodgeNumberRule.Assign(new[] { E(30, signA, chalet, 1, signA), E(31, signA, chalet, 2, signA), E(32, signA, chalet, 3, signA) }, writes, shown);
            check(writes.Count == 0 && shown[0] == 1 && shown[1] == 2 && shown[2] == 3, "LN8b", "three held numbers: no writes, each shown (stable across passes and loads)");

            // LN9-LN12: LodgeNumberRule.DisplayName, the player's custom name as the Guests row shows it (null = the tier word and number).
            const string plain = "Eagle's Nest {NAME} $1";
            check(ReferenceEquals(LodgeNumberRule.DisplayName(plain), plain), "LN9", "a clean name is kept as it is, braces and $ included");
            check(LodgeNumberRule.DisplayName(null) == null && LodgeNumberRule.DisplayName("") == null && LodgeNumberRule.DisplayName(" \t\n ") == null,
                  "LN10", "no name, empty or white space only: null (the number shows)");
            check(LodgeNumberRule.DisplayName("  Top\r\n\tHut \u2028 Two  ") == "Top Hut Two", "LN11", "control characters and separators become one space, ends trimmed");
            string longName = new string('W', 120);
            string cut = LodgeNumberRule.DisplayName(longName);
            check(cut.Length == LodgeNumberRule.NameMaxChars && cut.EndsWith("\u2026") && cut.StartsWith("WWW"), "LN12",
                  $"a 120-letter name is cut to {LodgeNumberRule.NameMaxChars} with an ellipsis (got {cut.Length})");
            string pairs = new string('a', LodgeNumberRule.NameMaxChars - 2) + "\U0001F3BF\U0001F3BF";   // the cut falls inside a surrogate pair
            string pairCut = LodgeNumberRule.DisplayName(pairs);
            check(!char.IsHighSurrogate(pairCut[pairCut.Length - 2]) && pairCut.EndsWith("\u2026") && pairCut.Length <= LodgeNumberRule.NameMaxChars,
                  "LN12b", "the cut never splits a surrogate pair");
            check(LodgeNumberRule.DisplayName(new string('x', LodgeNumberRule.NameMaxChars)).Length == LodgeNumberRule.NameMaxChars, "LN12c",
                  "a name exactly at the limit is not cut");
        }

        private static LodgeDef Lodge(string id)
        {
            foreach (LodgeDef l in SkiCatalog.Lodges)
            {
                if (l.Id == id)
                    return l;
            }
            throw new InvalidOperationException("no lodge row " + id);
        }
    }
}
