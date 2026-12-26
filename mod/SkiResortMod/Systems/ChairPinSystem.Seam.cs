// Developer test, off in every release and set only by the test bridge (op midseam): cabins that seem to run through a mid station.
// The two loops stay two loops, with their own riders and their own hold. OpenSeams replaces the turn around the wheel, at the lower top
// and at the upper base, by two straight runs to the seam between the stations. A cabin that reaches the seam jumps to the other side.
// SyncSeams gives both loops the same seconds between cabins and puts them in step (MidSeamRules), so that a cabin of the other loop
// takes its place in the same frame. While one of the two lifts stands, both turn around their wheels as before.
// Switching jumps every cabin of the two lifts once. Nothing is saved.

using System.Collections.Generic;
using System.Text;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        private static bool s_MidSeam;

        private const float SeamOffsetM = 1f;   // the two up lanes (and the two down lanes) may lie this far apart across the line

        private struct Seam
        {
            public LiftLoopCache.Loop Lower, Upper;
            public float3 Up, Down, Axis;            // the seam on the way up and on the way down, and the way up
            public double LowerS, UpperS;            // the seam's place along each loop
            public bool Runs;                        // in step (SyncSeams)
        }

        private readonly List<Seam> m_Seams = new List<Seam>();
        private readonly StringBuilder m_SeamText = new StringBuilder();
        private int m_SeamHeld;   // how many lifts of the city's mid stations stood at the last rebuild

        /// <summary>The test bridge's switch, by reflection: "on", "off", or anything else to read. Answers what the seams do and where to put the
        /// camera.</summary>
        internal string DevSeam(string action)
        {
            if (action == "on" || action == "off")
            {
                s_MidSeam = action == "on";
                RequestImmediateRebuild("mid station seam test " + action);
            }
            return (s_MidSeam ? "on\n" : "off\n") + m_SeamText;
        }

        private bool SeamHolds(LiftLoopCache.Loop loop) =>
            m_Holds.TryGetValue(HoldKey(loop.m_BaseStation, loop.m_TopStation), out LoopHold hold) && hold.Held;

        private LiftLoopCache.Loop LoopAt(Entity station)
        {
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                if (m_LoopCache.m_Loops[l].m_BaseStation == station || m_LoopCache.m_Loops[l].m_TopStation == station)
                    return m_LoopCache.m_Loops[l];
            return null;
        }

        private int HeldAtSeams()
        {
            MidStationSystem mid = World.GetExistingSystemManaged<MidStationSystem>();
            int held = 0;
            for (int i = 0; mid != null && i < mid.Pairs.Count; i++)
            {
                LiftLoopCache.Loop lower = LoopAt(mid.Pairs[i].Top), upper = LoopAt(mid.Pairs[i].Base);
                held += (lower != null && SeamHolds(lower) ? 1 : 0) + (upper != null && SeamHolds(upper) ? 1 : 0);
            }
            return held;
        }

        /// <summary>After the hold poll: a lift at a seam stopped or started, so the loops are built again.</summary>
        private void SeamsAfterPoll()
        {
            if (s_MidSeam && HeldAtSeams() != m_SeamHeld)
                RequestImmediateRebuild("mid station seam test: a lift stopped or started");
        }

        /// <summary>Right after the loops are built, before anything reads their length.</summary>
        private void OpenSeams()
        {
            m_Seams.Clear();
            m_SeamText.Clear();
            m_SeamHeld = 0;
            if (!s_MidSeam)
                return;
            m_SeamHeld = HeldAtSeams();
            MidStationSystem mid = World.GetExistingSystemManaged<MidStationSystem>();
            for (int i = 0; mid != null && i < mid.Pairs.Count; i++)
            {
                LiftLoopCache.Loop lower = LoopAt(mid.Pairs[i].Top), upper = LoopAt(mid.Pairs[i].Base);
                string why = lower == null || upper == null ? "a line is not closed"
                    : SeamHolds(lower) || SeamHolds(upper) ? "a lift stands"
                    : InSeam(lower) || InSeam(upper) ? "a lift has a seam already (one per lift in this test)"
                    : Open(mid, mid.Pairs[i], lower, upper);
                if (why != null)
                    m_SeamText.Append("mid station ").Append(i + 1).Append(": the cabins turn, ").Append(why).Append('\n');
            }
        }

        private bool InSeam(LiftLoopCache.Loop loop)
        {
            for (int i = 0; i < m_Seams.Count; i++)
                if (m_Seams[i].Lower == loop || m_Seams[i].Upper == loop)
                    return true;
            return false;
        }

        private string Open(MidStationSystem mid, MidStationRules.Pair<Entity> pair, LiftLoopCache.Loop lower, LiftLoopCache.Loop upper)
        {
            if (!mid.TryGetStation(pair.Top, out MidStationRules.Station<Entity> top) || !mid.TryGetStation(pair.Base, out MidStationRules.Station<Entity> bas))
                return "a station is gone";
            if (!LiftLoopCache.TryTurn(lower, true, out float3 lowerIn, out float3 lowerOut, out float lowerY) ||
                !LiftLoopCache.TryTurn(upper, false, out float3 upperIn, out float3 upperOut, out float upperY))
                return "no turn found";
            float3 axis = bas.At.Position - top.At.Position;
            axis.y = 0f;
            axis = math.normalizesafe(axis, new float3(0f, 0f, 1f));
            // the seam: midway between the two lot fronts
            float3 plane = 0.5f * (top.At.Position + axis * top.Def.FrontLocalZ + bas.At.Position - axis * bas.Def.FrontLocalZ);
            plane.y = 0.5f * (lowerY + upperY);
            float3 OnPlane(float3 p)
            {
                p += axis * math.dot(plane - p, axis);
                p.y = plane.y;
                return p;
            }
            float3 up1 = OnPlane(lowerIn), up2 = OnPlane(upperOut), down1 = OnPlane(upperIn), down2 = OnPlane(lowerOut);
            if (math.distance(up1, up2) > SeamOffsetM || math.distance(down1, down2) > SeamOffsetM)
                return HoldInv($"the lanes do not meet ({math.distance(up1, up2):F2} m up, {math.distance(down1, down2):F2} m down)");
            var seam = new Seam { Lower = lower, Upper = upper, Up = 0.5f * (up1 + up2), Down = 0.5f * (down1 + down2), Axis = axis };
            if (!LiftLoopCache.OpenTurn(lower, true, seam.Up, seam.Down, out seam.LowerS) || !LiftLoopCache.OpenTurn(upper, false, seam.Down, seam.Up, out seam.UpperS))
                return "no turn found";
            m_Seams.Add(seam);
            return null;
        }

        private readonly List<int> m_SeamOrder = new List<int>();

        /// <summary>The loop's cabins on the even pitch, in their order, the first one at <paramref name="firstM"/>.</summary>
        private void EvenFrom(LiftLoopCache.Loop loop, double firstM)
        {
            double pitch = loop.m_Length / loop.m_Offsets.Count;
            for (int k = 0; k < m_SeamOrder.Count; k++)
                loop.m_Offsets[m_SeamOrder[k]] = Wrap(firstM + k * pitch, loop.m_Length);
        }

        private double OrderOf(LiftLoopCache.Loop loop)
        {
            m_SeamOrder.Clear();
            for (int i = 0; i < loop.m_Offsets.Count; i++)
                m_SeamOrder.Add(i);
            m_SeamOrder.Sort((a, b) => Wrap(loop.m_Offsets[a], loop.m_Length).CompareTo(Wrap(loop.m_Offsets[b], loop.m_Length)));
            return Wrap(loop.m_Offsets[m_SeamOrder[0]], loop.m_Length);
        }

        private static double Wrap(double s, double length) => s - System.Math.Floor(s / length) * length;

        /// <summary>After the slots are set: the speeds and offsets that make both loops reach the seam together.</summary>
        private void SyncSeams()
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                Seam seam = m_Seams[i];
                LiftLoopCache.Loop lower = seam.Lower, upper = seam.Upper;
                m_SeamText.Append("mid station: ");
                if (lower.m_Offsets.Count == 0 || upper.m_Offsets.Count == 0)
                {
                    m_SeamText.Append("no cabins\n");
                    continue;
                }
                double lowerPitch = lower.m_Length / lower.m_Offsets.Count, upperPitch = upper.m_Length / upper.m_Offsets.Count;
                double upperFirst = OrderOf(upper), lowerFirst = OrderOf(lower);
                if (!MidSeamRules.Meet(lower.m_SpeedMps, lowerPitch, seam.LowerS, lowerFirst, upperPitch, seam.UpperS, upperFirst, out MidSeamRules.Beat beat))
                {
                    m_SeamText.Append(HoldInv($"not in step, the pitches differ too much ({lowerPitch:F1} and {upperPitch:F1} m)\n"));
                    continue;
                }
                EvenFrom(lower, lowerFirst);
                OrderOf(upper);
                EvenFrom(upper, beat.UpperFirstM);
                lower.m_SpeedMps = beat.LowerMps;
                upper.m_SpeedMps = beat.UpperMps;
                seam.Runs = true;
                m_Seams[i] = seam;
                float3 c = 0.5f * (seam.Up + seam.Down), side = math.normalizesafe(seam.Up - seam.Down, new float3(1f, 0f, 0f));
                m_SeamText.Append(HoldInv($"in step, a cabin every {lowerPitch / beat.LowerMps:F2} s, {beat.LowerMps:F3} and {beat.UpperMps:F3} m/s, "))
                          .Append(HoldInv($"pitch {lowerPitch:F2} and {upperPitch:F2} m, seam at {Spot(c)}\n"));
                Camera("side", seam.Up + side * 14f - new float3(0f, 1f, 0f), seam.Up - new float3(0f, 2f, 0f));
                Camera("side, close", seam.Up + side * 6f - new float3(0f, 1.5f, 0f), seam.Up - new float3(0f, 2f, 0f));
                Camera("along the line, from below", c - seam.Axis * 45f + new float3(0f, 6f, 0f), c - new float3(0f, 2f, 0f));
                Camera("from above", c + side * 22f - seam.Axis * 8f + new float3(0f, 26f, 0f), c);
            }
        }

        private static string Spot(float3 p) => HoldInv($"({p.x:F1}, {p.y:F1}, {p.z:F1})");

        /// <summary>One camera spot in the form of the bridge's op pm.</summary>
        private void Camera(string name, float3 from, float3 at) =>
            m_SeamText.Append("  ").Append(name).Append(HoldInv($": cam {{x: {from.x:F1}, y: {from.y:F1}, z: {from.z:F1}, at: [{at.x:F1}, {at.y:F1}, {at.z:F1}]}}\n"));
    }
}
