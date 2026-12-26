// A mid station: the top station of a lower gondola and the base station of an upper gondola, front to front on one level. The upper lift
// goes straight on or leaves at an angle to the left or right (MidBend).
// The two stay two lifts, in the save as well. Of the pair only the choice for the summer is saved: every reader asks these rules again, by where the two
// stations stand. So deleting or moving one half leaves a normal gondola, and two stations that stood right before count at once.
// Pure (LiftBatch, MidStationTests). Station frame: the line leaves along local -z, the lot's front edge is at +FrontLocalZ.
// Engine notes: EngineNotes/MidStationSystem.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Which way the upper lift leaves a mid station, as seen riding up.</summary>
    public enum MidBend : sbyte
    {
        Left = -1,
        Straight = 0,
        Right = 1,
    }

    public static partial class MidStationRules
    {
        /// <summary>The lift type that can have a mid station.</summary>
        public const string LiftTypeId = "gondola";

        /// <summary>Clear ground between the two lot fronts of a snapped pair, m. It keeps the game's overlap test off the shared edge.</summary>
        public const float GapM = 0.05f;

        /// <summary>A station on the cursor snaps when its center is this near to the mate's place, m on the map.</summary>
        public const float SnapM = 12f;

        /// <summary>The angle of a pair to the left or right.</summary>
        public const float BendDeg = 30f;

        /// <summary>At an angle both fronts turn around one point, this far beside the center line: just outside the corners of the two lots (24 m
        /// wide). So the corners keep the gap of a straight pair, and both lanes run in arcs around it.</summary>
        public const float PivotSideM = 12.1f;

        /// <summary>How far a player turns the held station for the next choice.</summary>
        public const float TurnStepDeg = 30f;

        // At an angle the halves have to stand near the exact place. The piece between them stands only where it fits.
        public const float MaxBendOffM = 1.5f, FitsOffM = 0.5f, FitsYawDeg = 2f;

        // What still counts as a pair. Stations that a player set by hand stand a little off.
        public const float MinGapM = -1f, MaxGapM = 4f, MaxLateralM = 2f, MaxYawDeg = 5f, MaxStepM = 1.5f;

        public struct Pose
        {
            public float3 Position;
            public quaternion Rotation;
        }

        /// <summary>One gondola station of the census.</summary>
        public struct Station<T>
        {
            public T Id;
            public bool IsBase;
            public Pose At;
            public StationDef Def;
        }

        /// <summary>A lower lift's top station and the upper lift's base station.</summary>
        public struct Pair<T>
        {
            public T Top, Base;
            public MidBend Bend;
        }

        /// <summary>The station can be half of a mid station.</summary>
        public static bool CanBeHalf(StationDef def) =>
            def != null && def.LiftTypeId == LiftTypeId && math.isfinite(def.FrontLocalZ) && def.FrontLocalZ > 0f;

        /// <summary>Where the other half stands: front to front with <paramref name="partner"/>, turned around, on the same level.</summary>
        public static Pose MatePose(in Pose partner, StationDef partnerDef, StationDef ownDef) => new Pose
        {
            Position = partner.Position + math.mul(partner.Rotation, new float3(0f, 0f, partnerDef.FrontLocalZ + ownDef.FrontLocalZ + GapM)),
            Rotation = math.normalize(math.mul(partner.Rotation, quaternion.RotateY(math.PI))),
        };

        /// <summary>The other half at an angle: the straight place, turned around the point beside the two inner corners. Left stays left as seen riding
        /// up, whichever half stands already.</summary>
        public static Pose MatePose(in Pose partner, StationDef partnerDef, StationDef ownDef, MidBend bend)
        {
            Pose straight = MatePose(partner, partnerDef, ownDef);
            if (bend == MidBend.Straight)
                return straight;
            float side = partnerDef.Role == StationRole.Top ? (float)bend : -(float)bend;   // the upper half looks down the hill
            float3 pivot = partner.Position + math.mul(partner.Rotation, new float3(PivotSideM * side, 0f, partnerDef.FrontLocalZ));
            // Without the gap: the pivot keeps the corners apart
            float3 mate = partner.Position + math.mul(partner.Rotation, new float3(0f, 0f, partnerDef.FrontLocalZ + ownDef.FrontLocalZ));
            quaternion turn = quaternion.RotateY(math.radians(BendDeg * side));
            return new Pose { Position = pivot + math.mul(turn, mate - pivot), Rotation = math.normalize(math.mul(turn, straight.Rotation)) };
        }

        /// <summary>Where the piece between two halves at an angle stands: on the center line in the middle of the turn, its +z away from the
        /// point both fronts turn around.</summary>
        public static Pose BendPose(in Pose top, StationDef topDef, MidBend bend)
        {
            float side = (float)bend;
            float3 pivot = top.Position + math.mul(top.Rotation, new float3(PivotSideM * side, 0f, topDef.FrontLocalZ));
            float3 away = math.mul(quaternion.RotateY(math.radians(0.5f * BendDeg * side)), math.mul(top.Rotation, new float3(-side, 0f, 0f)));
            return new Pose { Position = pivot + PivotSideM * away, Rotation = quaternion.LookRotationSafe(away, math.up()) };
        }

        /// <summary>The hub offers the angle: a station in the city could be the other half, and no loose line end is in reach. A station joins such an
        /// end first, so the angle would do nothing there.</summary>
        public static bool OffersAngle(bool freeHalf, bool endInReach) => freeHalf && !endInReach;

        /// <summary>The choice after the player turned the held station by <paramref name="turnedDeg"/> (clockwise from above): each TurnStepDeg goes from
        /// Straight to Right to Left and back to Straight. The rest of the turn stays for the next call.</summary>
        public static MidBend Turned(MidBend bend, ref float turnedDeg)
        {
            int steps = (int)(turnedDeg / TurnStepDeg);
            if (steps == 0)
                return bend;
            turnedDeg -= steps * TurnStepDeg;
            if (math.abs(turnedDeg) < 0.5f * TurnStepDeg + 0.1f)
                turnedDeg = 0f;   // one click of the game is 45 degrees and one step
            int at = (((int)bend + steps) % 3 + 3) % 3;
            return at == 2 ? MidBend.Left : (MidBend)at;
        }

        /// <summary>How the two fronts lie to each other: the gap between them along the line, the offset across it, the turn away from
        /// straight and the step in height.</summary>
        public static void Measure(in Pose top, StationDef topDef, in Pose bas, StationDef baseDef, out float gapM, out float lateralM,
                                   out float yawDeg, out float stepM)
        {
            float2 axis = -StationAlign.Axis(top.Rotation);   // from the lower lift's top station toward the upper lift
            float2 d = bas.Position.xz - top.Position.xz;
            gapM = math.dot(d, axis) - topDef.FrontLocalZ - baseDef.FrontLocalZ;
            lateralM = math.abs(StationAlign.Cross(axis, d));
            yawDeg = math.abs(StationAlign.SignedAngleDeg(axis, StationAlign.Axis(bas.Rotation)));
            stepM = math.abs(bas.Position.y - top.Position.y);
        }

        /// <summary>A guest who comes down to the mid station goes on down with the lower lift: on the way home
        /// (<paramref name="leaving"/>), and always while the ski season is closed (<paramref name="seasonClosed"/>: a sightseer was at the
        /// summit). Not when its lodge is nearer to the mid station than to the valley.</summary>
        public static bool GoesOnDown(bool leaving, bool seasonClosed, float lodgeToMidM, float lodgeToValleyM) =>
            (leaving || seasonClosed) && lodgeToValleyM <= lodgeToMidM;

        /// <summary>A sightseer at the top of the lower lift changes to the upper one: the ski season is closed, its day is not over
        /// (<paramref name="staysOut"/>), and the upper lift takes guests and brings it up in time.</summary>
        public static bool GoesOnUp(bool seasonClosed, bool staysOut, bool upperTakes, bool inTime) => seasonClosed && staysOut && upperTakes && inTime;

        /// <summary>Gondolas with a mid station carry sightseers in summer. Off: every gondola stands in summer, the hub offers no choice, and
        /// each new pair is saved as closed in summer.</summary>
        public static readonly bool SummerRides = false;

        /// <summary>The choice of a pair that has none yet: open in summer, unless the first pass of a load found it (<paramref name="firstPass"/>).
        /// That pair is from a save without the choice. It would start to cost its full upkeep in summer, and nobody asked for that.</summary>
        public static bool OpensInSummer(bool firstPass) => SummerRides && !firstPass;

        /// <summary>Whether the cabins of a pair go on turning at the mid station. <paramref name="old"/>: they did so far. The first pass of a load
        /// (<paramref name="firstPass"/>) finds it without a summer choice (<paramref name="chosen"/> false): it comes from a save from before mid
        /// stations, and nobody asked for the change. A pair that forms in play (not <paramref name="known"/>) runs through.</summary>
        public static bool KeepsTurning(bool old, bool firstPass, bool known, bool chosen) => firstPass ? old || !chosen : old && known;

        /// <summary>The pair runs for sightseers off-season: the player has it open in summer, and both lifts are complete and open.</summary>
        public static bool RunsInSummer(bool openInSummer, bool lowerComplete, bool upperComplete, bool lowerClosed, bool upperClosed) =>
            openInSummer && lowerComplete && upperComplete && !lowerClosed && !upperClosed;

        /// <summary>The two stations stand as a mid station.</summary>
        public static bool IsPair(in Pose top, StationDef topDef, in Pose bas, StationDef baseDef) => IsPair(top, topDef, bas, baseDef, out _);

        /// <summary>The two stations stand as a mid station, and which way it turns.</summary>
        public static bool IsPair(in Pose top, StationDef topDef, in Pose bas, StationDef baseDef, out MidBend bend)
        {
            bend = MidBend.Straight;
            if (!CanBeHalf(topDef) || !CanBeHalf(baseDef) || topDef.Role != StationRole.Top || baseDef.Role != StationRole.Base)
                return false;
            Measure(top, topDef, bas, baseDef, out float gap, out float lateral, out float yaw, out float step);
            if (gap >= MinGapM && gap <= MaxGapM && lateral <= MaxLateralM && yaw <= MaxYawDeg && step <= MaxStepM)
                return true;
            if (step > MaxStepM || math.abs(yaw - BendDeg) > MaxYawDeg)
                return false;
            foreach (MidBend b in s_Bends)
                if (Off(top, topDef, bas, baseDef, b, out float off, out float turned) && off <= MaxBendOffM && turned <= MaxYawDeg)
                {
                    bend = b;
                    return true;
                }
            return false;
        }

        private static readonly MidBend[] s_Bends = { MidBend.Left, MidBend.Right };

        /// <summary>How far the base station stands from its exact place at this angle: on the map, and turned.</summary>
        private static bool Off(in Pose top, StationDef topDef, in Pose bas, StationDef baseDef, MidBend bend, out float offM, out float yawDeg)
        {
            Pose exact = MatePose(top, topDef, baseDef, bend);
            offM = math.distance(exact.Position.xz, bas.Position.xz);
            yawDeg = math.abs(StationAlign.SignedAngleDeg(StationAlign.Axis(exact.Rotation), StationAlign.Axis(bas.Rotation)));
            return math.isfinite(offM + yawDeg);
        }

        /// <summary>The piece between two halves at an angle fits: they stand where the snap puts them, or very near.</summary>
        public static bool BendFits(in Pose top, StationDef topDef, in Pose bas, StationDef baseDef, MidBend bend) =>
            bend != MidBend.Straight && Off(top, topDef, bas, baseDef, bend, out float off, out float yaw) && off <= FitsOffM && yaw <= FitsYawDeg &&
            math.abs(bas.Position.y - top.Position.y) <= 0.5f * FitsOffM;

        /// <summary>Every pair among the stations. A station is in one pair at most: two stations that both fit take the nearer one.</summary>
        public static void FindPairs<T>(IReadOnlyList<Station<T>> stations, List<Pair<T>> into)
        {
            into.Clear();
            for (int b = 0; b < stations.Count; b++)
            {
                if (!stations[b].IsBase)
                    continue;
                int t = Nearest(stations, b);
                if (t >= 0 && Nearest(stations, t) == b && IsPair(stations[t].At, stations[t].Def, stations[b].At, stations[b].Def, out MidBend bend))
                    into.Add(new Pair<T> { Top = stations[t].Id, Base = stations[b].Id, Bend = bend });
            }
        }

        private static int Nearest<T>(IReadOnlyList<Station<T>> stations, int of)
        {
            Station<T> s = stations[of];
            int best = -1;
            float bestSq = float.MaxValue;
            for (int i = 0; i < stations.Count; i++)
            {
                Station<T> o = stations[i];
                if (o.IsBase == s.IsBase)
                    continue;
                float sq = math.distancesq(o.At.Position.xz, s.At.Position.xz);
                if (sq >= bestSq || !(s.IsBase ? IsPair(o.At, o.Def, s.At, s.Def) : IsPair(s.At, s.Def, o.At, o.Def)))
                    continue;
                best = i;
                bestSq = sq;
            }
            return best;
        }

        /// <summary>The place a station on the cursor snaps to: the nearest free front of a station of the other role. <paramref name="taken"/>
        /// = the stations that cannot be the partner (in a pair already, the one being moved, the other end of its own lift). At an angle the straight place
        /// is in reach too: a change of the angle under a resting cursor must not end the snap.</summary>
        public static bool TrySnap<T>(StationDef own, float2 cursorXz, IReadOnlyList<Station<T>> stations, Predicate<T> taken, out Pose mate, out T partner,
                                      MidBend bend = MidBend.Straight)
        {
            mate = default;
            partner = default;
            if (!CanBeHalf(own))
                return false;
            float bestSq = SnapM * SnapM;
            bool any = false;
            for (int i = 0; i < stations.Count; i++)
            {
                Station<T> s = stations[i];
                if (s.IsBase == (own.Role == StationRole.Base) || !CanBeHalf(s.Def) || taken(s.Id))
                    continue;
                Pose at = MatePose(s.At, s.Def, own, bend);
                float sq = math.min(math.distancesq(at.Position.xz, cursorXz), math.distancesq(MatePose(s.At, s.Def, own).Position.xz, cursorXz));
                if (sq > bestSq)
                    continue;
                bestSq = sq;
                mate = at;
                partner = s.Id;
                any = true;
            }
            return any;
        }

        /// <summary><paramref name="p"/> after its station went from one place to the other, as a rigid body. The station's own place gives the new
        /// one to the last bit. The game finds the owner of a part only by an equal place (FindOwnersSystem.cs:83), and a net without an owner
        /// crashes the game when it is built (SubNetReferencesSystem.cs:64).</summary>
        public static float3 Carry(float3 p, in Pose from, in Pose to) =>
            p.Equals(from.Position) ? to.Position : to.Position + math.mul(to.Rotation, math.mul(math.inverse(from.Rotation), p - from.Position));

        public static quaternion Carry(quaternion r, in Pose from, in Pose to) =>
            r.Equals(from.Rotation) ? to.Rotation : math.normalize(math.mul(to.Rotation, math.mul(math.inverse(from.Rotation), r)));
    }
}
