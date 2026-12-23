// LodgeSupplyRule - the pure rules of the road-optional lodges (A-frame, Chalet, Grand: LodgeRoadRule.RoadOptional).
// At a road a lodge takes vanilla's services. Off-road, a cat track whose chain reaches a road lodge or a bus depot supplies it: city
// utilities off, no warnings, no fee (LodgeSupplySystem). A track reaches a building within LinkMeters of its lot, or anywhere in the outline
// of its base area (BaseLinkRules). Without a chain vanilla's consumers stay, and our "not connected" icon replaces theirs (ReplacesUtilityIcons).
// The chain walks LiftServedRule.RunLinks over tracks only, in one ski area. A lost link is held for HoldFrames so a section redo flips nothing.
// Guests still arrive only through a road lodge or the depot: an off-road lodge is never a ski-day target and has no parking row.
// Pure file: linked into tests/BuildingBatch (LodgeSupplyTests). Engine notes: EngineNotes/LodgeSupplySystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One lodge's published supply with its hold. A plain value the caller keeps per lodge.</summary>
    public struct LodgeSupplyState
    {
        public bool Known;        // seen at least once since the load
        public bool Supplied;     // the published answer
        public bool Losing;       // the raw answer has read false since LostSince, and Supplied still holds
        public uint LostSince;    // the sim frame of the first false read of this streak
    }

    /// <summary>Which end of an unlinked lodge's cat track stops short.</summary>
    internal enum LodgeSupplyGapKind : byte
    {
        None = 0,
        /// <summary>The lodge's track ends short of a road lodge or bus depot.</summary>
        ToRoot = 1,
        /// <summary>The lodge's track ends short of a track that is linked.</summary>
        ToLinkedTrack = 2,
        /// <summary>A linked track ends short of the lodge.</summary>
        ToLodge = 3,
    }

    /// <summary>Meters: how much longer the track has to be to link. Root is the index of the chain root for ToRoot, else -1.</summary>
    internal struct LodgeSupplyGap
    {
        public LodgeSupplyGapKind Kind;
        public float Meters;
        public int Root;
    }

    /// <summary>What the switch does with one road-optional lodge.</summary>
    public enum LodgeSupplyMode : byte
    {
        /// <summary>A road edge: vanilla's consumers, plus mail and crime (clearing RequireRoad dropped them).</summary>
        Road = 0,
        /// <summary>No road edge, no chain: vanilla's consumers, and our "not connected" icon in place of their icons.</summary>
        Unsupplied = 1,
        /// <summary>No road edge, a chain: the five consumers off, icons and factors cleaned.</summary>
        OffGrid = 2,
    }

    /// <summary>The vanilla icons that our "not connected" icon stands in for: the utilities, and the missing workers, who cannot get there.</summary>
    [System.Flags]
    public enum LodgeUtilityIcons : byte
    {
        None = 0,
        NoElectricity = 1,
        BuildingBottleneck = 2,
        Water = 4,
        Sewage = 8,
        DirtyWater = 16,
        Garbage = 32,
        Workers = 64,
        EducatedWorkers = 128,
    }

    /// <summary>What the city's utility systems last judged on one building: the state behind their icons. A missing consumer leaves its
    /// fields at 0.</summary>
    public struct LodgeUtilityState
    {
        public bool NoElectricity, BuildingBottleneck;   // ElectricityConsumerFlags
        public int FreshCooldown, SewageCooldown;        // WaterConsumer
        public float Pollution;                          // WaterConsumer
        public bool GarbagePiledUp;                      // GarbageProducerFlags
        public bool Workers, EducatedWorkers;            // WorkProvider: the game holds its icon as raised
    }

    public static class LodgeSupplyRule
    {
        /// <summary>Our icon shows and the vanilla utility icons go: only off-road with no chain. A lodge at a road keeps vanilla's.</summary>
        public static bool ReplacesUtilityIcons(LodgeSupplyMode mode)
        {
            return mode == LodgeSupplyMode.Unsupplied;
        }

        /// <summary>The vanilla icons to raise again when our icon leaves a lodge. The game adds an icon only when its state flips
        /// (DispatchElectricitySystem.SetWarning, DispatchWaterSystem.HandleCooldown, GarbageAccumulationSystem.AddWarningIfNeeded), so one
        /// removed while the warning lasts never comes back by itself. At a road: every icon whose warning still stands. On a chain: none,
        /// the consumers are gone. <paramref name="waterAlert"/> = DispatchWaterSystem.kAlertCooldown, <paramref name="maxPollution"/> =
        /// WaterPipeParameterData.m_MaxToleratedPollution.</summary>
        public static LodgeUtilityIcons IconsToRestore(LodgeSupplyMode mode, bool hadOurIcon, in LodgeUtilityState s, int waterAlert, float maxPollution)
        {
            var icons = LodgeUtilityIcons.None;
            if (mode != LodgeSupplyMode.Road || !hadOurIcon)
                return icons;   // on a chain the utility consumers are gone and the jobs move to the road lodge
            if (s.Workers) icons |= LodgeUtilityIcons.Workers;
            if (s.EducatedWorkers) icons |= LodgeUtilityIcons.EducatedWorkers;
            if (s.NoElectricity) icons |= LodgeUtilityIcons.NoElectricity;
            if (s.BuildingBottleneck) icons |= LodgeUtilityIcons.BuildingBottleneck;
            if (s.FreshCooldown >= waterAlert) icons |= LodgeUtilityIcons.Water;
            if (s.SewageCooldown >= waterAlert) icons |= LodgeUtilityIcons.Sewage;
            if (s.Pollution > maxPollution) icons |= LodgeUtilityIcons.DirtyWater;
            if (s.GarbagePiledUp) icons |= LodgeUtilityIcons.Garbage;
            return icons;
        }

        /// <summary>Vanilla's utility dispatch runs once per this many sim frames, at DispatchWaterOffset and DispatchElectricityOffset
        /// (DispatchWaterSystem / DispatchElectricitySystem GetUpdateInterval and GetUpdateOffset).</summary>
        public const uint DispatchInterval = 128u, DispatchWaterOffset = 62u, DispatchElectricityOffset = 126u;

        /// <summary>A dispatch frame lies in (<paramref name="lastFrame"/>, <paramref name="nowFrame"/>]: vanilla may have queued a water,
        /// sewage or power icon since the last look. Several sim frames can pass per rendered frame, and the counter may wrap.</summary>
        public static bool DispatchRan(uint lastFrame, uint nowFrame)
        {
            return Crossed(lastFrame, nowFrame, DispatchWaterOffset) || Crossed(lastFrame, nowFrame, DispatchElectricityOffset);
        }

        private static bool Crossed(uint last, uint now, uint offset)
        {
            return unchecked(now - offset) / DispatchInterval != unchecked(last - offset) / DispatchInterval;
        }

        /// <summary>Updates between two checks that need no dispatch frame: garbage raises its icon on a frame of its own.</summary>
        public const int IconPollUpdates = 64;

        /// <summary>One game hour in sim frames (= LiftClosedRule.HoldFrames). Our number, not vanilla's: a flip costs a re-add, a hold
        /// costs nothing, and it has to outlast deleting and redrawing a track section at any game speed.</summary>
        public const uint HoldFrames = 10923u;

        /// <summary>False: an off-grid lodge loses its power consumer with the other four. The game lights a building that has the consumer
        /// only when a power line reaches it, and one without it by its efficiency (ObjectInterpolateSystem.cs:337, 1368-1377). A kept
        /// consumer left every off-grid lodge black at night. True would keep it on a prefab with the game's OptionalElectricity.</summary>
        public const bool OffGridKeepsElectricity = false;

        /// <summary>Off-grid keeps power: the prefab has the flag and the switch is on.</summary>
        public static bool KeepsElectricity(bool prefabOptionalElectricity)
        {
            return OffGridKeepsElectricity && prefabOptionalElectricity;
        }

        /// <summary>A consumer the switch tagged Updated for and that is still missing is tagged again after this many updates of the
        /// switch. So a prefab whose archetype lacks one (InitializeSystem.cs:178-208) is not tagged every frame.</summary>
        public const int RetagUpdates = 256;

        /// <summary>Rows LodgeRoadSystem writes: every row but Base (which keeps the game's own road rule).</summary>
        public static bool WritesRoadFlags(LodgeRoadRule rule)
        {
            return rule != LodgeRoadRule.Base;
        }

        /// <summary>The roadless write on BuildingData.m_Flags (as uint, so the test host needs no game type).</summary>
        public static uint ClearRoadFlags(uint flags, uint requireAccess, uint requireRoad)
        {
            return flags & ~(requireAccess | requireRoad);
        }

        /// <summary>The Editor's way back: the game's value, only while the prefab still holds exactly what it wrote.</summary>
        public static bool TryRestoreRoadFlags(uint current, uint written, uint gameFlags, out uint restored)
        {
            restored = current == written ? gameFlags : current;
            return current == written;
        }

        /// <summary>A lodge row with a road edge that takes arrivals: a chain root, a ski-day target, a parking row. The Hut and Summit are
        /// not, even at a road.</summary>
        public static bool IsRoadLodge(LodgeRoadRule rule, bool hasRoad)
        {
            return hasRoad && (rule == LodgeRoadRule.Base || rule == LodgeRoadRule.RoadOptional);
        }

        /// <summary>Passes the ski-day road check without a road, and is never a claim target (SkiDayRules.LodgeFacts.NoRoadNeeded). At a
        /// road a road-optional lodge is a target. Off-road and unsupplied, it is rejected as before.</summary>
        public static bool NoRoadNeeded(LodgeRoadRule rule, bool hasRoad, bool supplied)
        {
            switch (rule)
            {
                case LodgeRoadRule.Base: return false;
                case LodgeRoadRule.RoadOptional: return !hasRoad && supplied;
                default: return true;
            }
        }

        /// <summary>Counts toward the hub's "not at a road" row.</summary>
        public static bool CountsAsNoRoad(LodgeRoadRule rule, bool hasRoad, bool supplied)
        {
            return !hasRoad && !NoRoadNeeded(rule, hasRoad, supplied);
        }

        /// <summary>The lodge's own jobs ride on the carrier (MountainJobsRules): it has no way for staff to arrive.</summary>
        public static bool JobsLeave(LodgeRoadRule rule, bool hasRoad, bool supplied)
        {
            return rule == LodgeRoadRule.RoadOptional && !hasRoad && supplied;
        }

        public static LodgeSupplyMode ModeOf(bool hasRoad, bool supplied)
        {
            return hasRoad ? LodgeSupplyMode.Road : supplied ? LodgeSupplyMode.OffGrid : LodgeSupplyMode.Unsupplied;
        }

        /// <summary>Tag Updated now? Road and Unsupplied want a missing consumer back through vanilla's path, at most once per RetagUpdates.
        /// OffGrid wants only the power consumer back, and only with <paramref name="keepsElectricity"/> (then <paramref name="consumerMissing"/>
        /// is the ElectricityConsumer alone).
        /// <paramref name="updatesSinceTag"/> &lt; 0: not tagged in this streak.</summary>
        public static bool ShouldTagUpdated(LodgeSupplyMode mode, bool consumerMissing, bool destroyedOrAbandoned, int updatesSinceTag,
                                            bool keepsElectricity = false)
        {
            // OffGrid asks the game for no consumer, except the power one of a lodge that keeps it (an old save's lodge lost it).
            if ((mode == LodgeSupplyMode.OffGrid && !keepsElectricity) || !consumerMissing || destroyedOrAbandoned)
                return false;
            return updatesSinceTag < 0 || updatesSinceTag >= RetagUpdates;
        }

        /// <summary>Mail and crime: added one by one, at a road only (a relocate back onto a road re-adds power, water and garbage, not these).</summary>
        public static bool AddsMailAndCrime(LodgeSupplyMode mode)
        {
            return mode == LodgeSupplyMode.Road;
        }

        /// <summary>One read of the raw answer. A true read publishes at once. A false read keeps Supplied until it has read false for
        /// HoldFrames (unchecked subtraction: the frame counter may wrap). Frames stop while paused, so a pause never runs the hold out.
        /// The first read starts from <paramref name="savedSupplied"/>, the shape the save holds, so a load flips nothing by
        /// itself.</summary>
        public static bool Step(ref LodgeSupplyState s, bool raw, uint nowFrame, bool savedSupplied)
        {
            if (!s.Known)
                Seed(ref s, savedSupplied);
            if (raw)
            {
                s.Supplied = true;
                s.Losing = false;
                return true;
            }
            if (!s.Supplied)
            {
                s.Losing = false;
                return false;
            }
            if (!s.Losing)
            {
                s.Losing = true;
                s.LostSince = nowFrame;
            }
            if (unchecked(nowFrame - s.LostSince) >= HoldFrames)
            {
                s.Supplied = false;
                s.Losing = false;
            }
            return s.Supplied;
        }

        public static void Seed(ref LodgeSupplyState s, bool savedSupplied)
        {
            s.Known = true;
            s.Supplied = savedSupplied;
            s.Losing = false;
        }

        /// <summary>A lodge at a road reads not supplied, with no hold: a road edge lost later starts from the raw answer alone. So the switch
        /// never strips a lodge on an answer computed while it was its own root.</summary>
        public static void AtRoad(ref LodgeSupplyState s)
        {
            s.Known = true;
            s.Supplied = false;
            s.Losing = false;
        }

        /// <summary>Does a track arrive at a building? Within LinkMeters of its lot (LiftServedRule.OutlinesLinked), or in the outline of its base
        /// (<paramref name="place"/>, null = no base known).</summary>
        public static bool Arrives(float2[] lot, BasePlace place, float2[] track) =>
            LiftServedRule.OutlinesLinked(lot, track) || BaseLinkRules.Enters(place, track);

        private static BasePlace At(IReadOnlyList<BasePlace> places, int i) => places != null && i < places.Count ? places[i] : null;

        /// <summary>Marks every track a root reaches: a track that Arrives at a root of its area, then along the links over tracks only.
        /// <paramref name="rootPlaces"/>: each root's base, as roots. Allocation-free once <paramref name="reached"/> and <paramref name="stack"/>
        /// have grown. Links never cross areas (RunLinks.Build), so the walk stays in the ski area it started in.</summary>
        public static void Reach(IReadOnlyList<float2[]> outlines, IReadOnlyList<int> areas, IReadOnlyList<bool> isTrack, LiftServedRule.RunLinks links,
                                 IReadOnlyList<float2[]> roots, IReadOnlyList<int> rootAreas, List<bool> reached, List<int> stack,
                                 IReadOnlyList<BasePlace> rootPlaces = null)
        {
            reached.Clear();
            stack.Clear();
            int n = outlines.Count;
            if (areas.Count < n) n = areas.Count;
            if (isTrack.Count < n) n = isTrack.Count;
            if (links.Count < n) n = links.Count;
            for (int i = 0; i < n; i++)
                reached.Add(false);
            for (int r = 0; r < roots.Count && r < rootAreas.Count; r++)
            {
                for (int i = 0; i < n; i++)
                {
                    if (reached[i] || !isTrack[i] || areas[i] != rootAreas[r] || !Arrives(roots[r], At(rootPlaces, r), outlines[i]))
                        continue;
                    reached[i] = true;
                    stack.Add(i);
                }
            }
            while (stack.Count > 0)
            {
                int run = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                links.NeighboursOf(run, out int first, out int count);
                for (int k = 0; k < count; k++)
                {
                    int m = links.Neighbour(first + k);
                    if (m >= n || reached[m] || !isTrack[m])
                        continue;
                    reached[m] = true;
                    stack.Add(m);
                }
            }
        }

        /// <summary>The raw answer for one off-road lodge: a reached track of its area Arrives at it.</summary>
        public static bool Supplied(float2[] lodge, int lodgeArea, IReadOnlyList<float2[]> outlines, IReadOnlyList<int> areas, IReadOnlyList<bool> reached,
                                    BasePlace place = null)
        {
            for (int i = 0; i < reached.Count; i++)
            {
                if (reached[i] && areas[i] == lodgeArea && Arrives(lodge, place, outlines[i]))
                    return true;
            }
            return false;
        }

        /// <summary>A linked cat track farther than this from an off-road lodge's lot is not taken for the lodge's own.</summary>
        public const float NearTrackMeters = 150f;

        /// <summary>Why an unsupplied off-road lodge has no chain although a cat track is there: where the track stops short and by how much.
        ///   * A track arrives at the lodge: what that track's chain lacks to the nearest chain root, or to a track a root reaches.
        ///   * None does: what the nearest reached track lacks to the lodge, up to NearTrackMeters from its lot.
        /// The distance left out is the one the link allows: LinkMeters, or the edge of the base's outline.
        /// Same area only. Runs with the chain walk, so only when an input changed.</summary>
        internal static LodgeSupplyGap Gap(float2[] lodge, int lodgeArea, IReadOnlyList<float2[]> outlines, IReadOnlyList<int> areas,
                                         IReadOnlyList<bool> isTrack, LiftServedRule.RunLinks links, IReadOnlyList<float2[]> roots,
                                         IReadOnlyList<int> rootAreas, IReadOnlyList<bool> reached, List<bool> own, List<int> stack,
                                         IReadOnlyList<BasePlace> rootPlaces = null, BasePlace place = null)
        {
            // The lodge as the one root: the tracks it could be supplied through.
            Reach(outlines, areas, isTrack, links, new[] { lodge }, new[] { lodgeArea }, own, stack, new[] { place });
            var gap = new LodgeSupplyGap { Root = -1 };
            float best = float.MaxValue;
            bool any = false;
            for (int i = 0; i < own.Count && i < reached.Count; i++)
            {
                if (!own[i])
                    continue;
                if (reached[i])
                    return new LodgeSupplyGap { Root = -1 };   // supplied: no gap
                any = true;
                for (int r = 0; r < roots.Count && r < rootAreas.Count; r++)
                {
                    float d = rootAreas[r] == lodgeArea ? MissingM(roots[r], At(rootPlaces, r), outlines[i]) : float.MaxValue;
                    if (d >= best)
                        continue;
                    best = d;
                    gap = new LodgeSupplyGap { Kind = LodgeSupplyGapKind.ToRoot, Meters = d, Root = r };
                }
                for (int k = 0; k < reached.Count; k++)
                {
                    float d = reached[k] && areas[k] == lodgeArea ? MissingM(outlines[i], null, outlines[k]) : float.MaxValue;
                    if (d >= best)
                        continue;
                    best = d;
                    gap = new LodgeSupplyGap { Kind = LodgeSupplyGapKind.ToLinkedTrack, Meters = d, Root = -1 };
                }
            }
            if (any)
                return gap;
            for (int k = 0; k < reached.Count; k++)
            {
                if (!reached[k] || areas[k] != lodgeArea || OutlineDistance(lodge, outlines[k]) > NearTrackMeters)
                    continue;
                float d = MissingM(lodge, place, outlines[k]);
                if (d >= best)
                    continue;
                best = d;
                gap = new LodgeSupplyGap { Kind = LodgeSupplyGapKind.ToLodge, Meters = d, Root = -1 };
            }
            return gap;
        }

        /// <summary>How much longer <paramref name="track"/> has to be to Arrive.</summary>
        private static float MissingM(float2[] lot, BasePlace place, float2[] track) =>
            math.max(0f, math.min(OutlineDistance(lot, track) - LiftServedRule.LinkMeters, BaseLinkRules.MissingM(place, track, AnyDistanceM)));

        private const float AnyDistanceM = 1e6f;

        /// <summary>The ground distance between two closed outlines that do not cross (linked outlines never get here).</summary>
        internal static float OutlineDistance(float2[] a, float2[] b)
        {
            float best = float.MaxValue;
            if (a == null || b == null)
                return best;
            for (int i = 0; i < a.Length; i++)
            {
                float2 a0 = a[i], a1 = a[i + 1 < a.Length ? i + 1 : 0];
                for (int j = 0; j < b.Length; j++)
                {
                    float2 b0 = b[j], b1 = b[j + 1 < b.Length ? j + 1 : 0];
                    best = math.min(best, math.min(SegmentDistanceSq(a0, b0, b1), SegmentDistanceSq(b0, a0, a1)));
                }
            }
            return best < float.MaxValue ? math.sqrt(best) : best;
        }

        private static float SegmentDistanceSq(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len = math.lengthsq(ab), t = len > 0f ? math.clamp(math.dot(p - a, ab) / len, 0f, 1f) : 0f;
            return math.lengthsq(a + ab * t - p);
        }

        /// <summary>The raw answer for a lodge that is only being placed at <paramref name="at"/>, whose area is not known yet: a reached track
        /// of any area within LinkMeters of its lot or, with <paramref name="basesOn"/>, in the circle it brings to a base, or in the outline of
        /// a base it would join (<paramref name="supplied"/>: the bases a reached track enters). A lift top that is in no base yet is left out:
        /// the line may still read "needs a cat track" where the built lodge is supplied through it.</summary>
        public static bool NearReached(float2[] lodge, IReadOnlyList<float2[]> outlines, IReadOnlyList<bool> reached, float2 at = default, bool basesOn = false,
                                       IReadOnlyList<BasePlace> supplied = null)
        {
            for (int i = 0; i < reached.Count && i < outlines.Count; i++)
            {
                if (reached[i] && (LiftServedRule.OutlinesLinked(lodge, outlines[i]) || (basesOn && BaseLinkRules.EntersCircle(at, outlines[i]))))
                    return true;
            }
            for (int b = 0; basesOn && supplied != null && b < supplied.Count; b++)
            {
                if (BaseLinkRules.WouldJoin(supplied[b], at))
                    return true;
            }
            return false;
        }
    }
}
