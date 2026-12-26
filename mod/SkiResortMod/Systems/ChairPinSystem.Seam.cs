// Cabins that run through a mid station. The two loops stay two loops, with their own riders and their own hold.
// - MakeSeams (at a build) gives each half its turn at the mid station and both the same seconds between cabins (LiftLoopSeam).
// - SeamStep (each pass) puts the cabins in step and opens the turns. Then a cabin that reaches the seam between the stations jumps to the other
//   side, and a cabin of the other loop takes its place in the same frame (MidSeamRules). The guests who ride on change with it
//   (SkiRiderSystem.Through.cs), and so does its number.
// - While one of the two lifts stands, or in a pair that may not (MidStationSystem.RidesThrough), the cabins of both round their wheels.
// Load-bearing: SeamStep runs after the hold poll and before the move pass, so a cabin and its guests cross in the same frame.
// Nothing is saved. Engine notes: EngineNotes/MidStationSystem.md

using System.Collections.Generic;
using System.Text;
using Game.Common;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        private const double SeamAheadM = 60.0;  // a guest decides this far before the seam at most, and is past the boarding point this far behind it

        private sealed class Seam
        {
            public Entity Top, Base, LowerBase;   // the mid station's two stations, and the lower lift's base
            public LiftLoopSeam Loops;
        }

        private List<Seam> m_Seams = new List<Seam>(2), m_OldSeams = new List<Seam>(2);
        private readonly List<(int Lower, int Upper)> m_CrossedCabins = new List<(int, int)>();
        private readonly List<(MidStationRules.Pair<Entity> Pair, float3 At)> m_PairOrder = new List<(MidStationRules.Pair<Entity>, float3)>();
        private readonly List<string> m_SeamWhy = new List<string>();   // per pair without a seam: why
        private bool m_SeamsFresh;          // the pairs of a load start in step
        private bool m_SeamsOff;            // the test bridge's switch, until the next load
        private int m_SeamRevision = -1;    // MidStationSystem.Revision at the last build
        private int m_SeamCrossings;        // this load
        private MidStationSystem m_Mid;
        private ChairNumberSystem m_NumberPlates;

        private MidStationSystem Mid => m_Mid ??= World.GetExistingSystemManaged<MidStationSystem>();

        private void ResetSeams()
        {
            m_Seams.Clear();
            m_OldSeams.Clear();
            m_SeamWhy.Clear();
            m_SeamsFresh = true;
            m_SeamsOff = false;
            m_SeamRevision = -1;
            m_SeamCrossings = 0;
        }

        // ================================================================ at a build

        private LiftLoopCache.Loop LoopAt(Entity station, bool top)
        {
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                if ((top ? m_LoopCache.m_Loops[l].m_TopStation : m_LoopCache.m_Loops[l].m_BaseStation) == station)
                    return m_LoopCache.m_Loops[l];
            return null;
        }

        /// <summary>After the roster, before the slots: the loops of every mid station get their turn there and their speed.</summary>
        private void MakeSeams()
        {
            (m_Seams, m_OldSeams) = (m_OldSeams, m_Seams);
            m_Seams.Clear();
            m_SeamWhy.Clear();
            MidStationSystem mid = Mid;
            m_SeamRevision = mid != null ? mid.Revision : -1;
            m_PairOrder.Clear();
            for (int i = 0; mid != null && i < mid.Pairs.Count; i++)
            {
                LiftLoopCache.Loop lower = LoopAt(mid.Pairs[i].Top, true);
                bool stands = mid.TryGetStation(lower != null ? lower.m_BaseStation : mid.Pairs[i].Top, out MidStationRules.Station<Entity> at);
                m_PairOrder.Add((mid.Pairs[i], stands ? at.At.Position : float3.zero));
            }
            m_PairOrder.Sort((a, b) => MidSeamRules.Order(a.At.y, a.At.x, a.At.z, b.At.y, b.At.x, b.At.z));
            for (int i = 0; i < m_PairOrder.Count; i++)
            {
                string why = MakeSeam(mid, m_PairOrder[i].Pair);
                if (why != null)
                    m_SeamWhy.Add(why);
            }
        }

        private string MakeSeam(MidStationSystem mid, MidStationRules.Pair<Entity> pair)
        {
            if (m_SeamsOff)
                return "switched off by the test bridge";
            LiftLoopCache.Loop lower = LoopAt(pair.Top, true), upper = LoopAt(pair.Base, false);
            if (lower == null || upper == null || lower == upper || lower.m_TypeIndex != upper.m_TypeIndex || lower.m_TypeIndex < 0)
                return "a line is not closed";
            if (!mid.RidesThrough(pair.Base))
                return "it stood in a save from before cabins ran through";
            if (!mid.TryGetStation(pair.Top, out MidStationRules.Station<Entity> top) || !mid.TryGetStation(pair.Base, out MidStationRules.Station<Entity> bas))
                return "a station is gone";
            LiftLoopSeam loops = LiftLoopSeam.Make(lower, upper, top.At.Position, top.Def.FrontLocalZ, bas.At.Position, bas.Def.FrontLocalZ,
                pair.Bend, math.mul(top.At.Rotation, math.forward()), math.mul(bas.At.Rotation, math.back()), out string why);
            if (loops != null)
                m_Seams.Add(new Seam { Top = pair.Top, Base = pair.Base, LowerBase = lower.m_BaseStation, Loops = loops });
            return why;
        }

        /// <summary>The clock a loop's cabins stand at: now, or the moment it stopped.</summary>
        private double ClockOf(LiftLoopCache.Loop loop, double timeS) => TryHeld(loop, out LoopHold hold) ? hold.FrozenTimeS : timeS;

        private bool SeamHeld(LiftLoopCache.Loop loop) => TryHeld(loop, out _);

        private bool TryHeld(LiftLoopCache.Loop loop, out LoopHold hold) =>
            m_Holds.TryGetValue(HoldKey(loop.m_BaseStation, loop.m_TopStation), out hold) && hold.Held;

        private static double Carried(in PrevSlot was, LiftLoopCache.Loop loop, double clock, double nextClock) =>
            LiftLoopSeam.Carried(was.m_Offset, was.m_Loop, loop, clock, nextClock);

        /// <summary>After the slots are set: a seam goes on as it was when every cabin of both loops kept its place, else the cabins turn first. The
        /// pairs of a load start in step, so nobody sees them get there. <paramref name="carried"/> = the loops that nothing moved.</summary>
        private void SettleSeams(double timeS, HashSet<int> carried)
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                Seam seam = m_Seams[i], old = m_OldSeams.Find(o => o.Top == seam.Top && o.Base == seam.Base);
                LiftLoopSeam loops = seam.Loops;
                if (m_SeamsFresh)
                {
                    loops.Start(ClockOf(loops.Lower, timeS), ClockOf(loops.Upper, timeS));
                    LogSeam(seam, "from the load on");
                }
                else if (old != null && carried.Contains(m_LoopCache.m_Loops.IndexOf(loops.Lower)) && carried.Contains(m_LoopCache.m_Loops.IndexOf(loops.Upper)))
                {
                    loops.Continue(old.Loops);
                }
                loops.Changed = false;   // the build itself renews the mover, the wheels and the sounds
                if (old != null && old.Loops.State == SeamState.Open && loops.State != SeamState.Open)
                {
                    HoldRiders()?.SeamClosed(seam.LowerBase, seam.Base);
                    LogSeam(seam, "the lift changed");
                }
            }
            for (int i = 0; i < m_OldSeams.Count; i++)
            {
                Seam old = m_OldSeams[i];
                if (m_Seams.Exists(s => s.Top == old.Top && s.Base == old.Base))
                    continue;
                HoldRiders()?.SeamClosed(old.LowerBase, old.Base);
                Mod.Log.Info($"{nameof(ChairPinSystem)} [mid station] {SkiLog.Ent(old.Base)}: no cabins run through any more");
            }
            m_OldSeams.Clear();
            if (Mid != null && Mid.Known)
                m_SeamsFresh = false;
        }

        // ================================================================ the hold poll

        private void SeamsBeforePoll()
        {
            for (int i = 0; i < m_Seams.Count; i++)
                m_Seams[i].Loops.BeforePoll(SeamHeld(m_Seams[i].Loops.Lower), SeamHeld(m_Seams[i].Loops.Upper));
        }

        /// <summary>The gate of a lift at a mid station: it may follow a little later (LiftLoopSeam.Stops).</summary>
        private LoopGate SeamGate(LiftLoopCache.Loop loop, LoopGate gate)
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                LiftLoopSeam loops = m_Seams[i].Loops;
                if (loops.Lower == loop || loops.Upper == loop)
                    return loops.Stops(loops.Lower == loop, gate == LoopGate.Hold) ? LoopGate.Hold : LoopGate.Run;
            }
            return gate;
        }

        private void SeamsAfterPoll()
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                if (m_Seams[i].Loops.AfterPoll(SeamHeld(m_Seams[i].Loops.Lower), SeamHeld(m_Seams[i].Loops.Upper)))
                    m_HoldPollFrame = uint.MaxValue;
            }
        }

        // ================================================================ each pass

        /// <summary><paramref name="dt"/> = the clock's way since the last pass.</summary>
        private void SeamStep(double timeS, double dt)
        {
            MidStationSystem mid = Mid;
            if (mid != null && mid.Revision != m_SeamRevision)
            {
                m_SeamRevision = mid.Revision;
                if (mid.Pairs.Count > 0 || m_Seams.Count > 0)
                    RequestImmediateRebuild("mid station");
            }
            for (int i = 0; i < m_Seams.Count; i++)
                Step(m_Seams[i], timeS, dt);
        }

        private void Step(Seam seam, double timeS, double dt)
        {
            LiftLoopSeam loops = seam.Loops;
            LiftLoopCache.Loop lower = loops.Lower, upper = loops.Upper;
            bool lowerHeld = SeamHeld(lower), upperHeld = SeamHeld(upper), turned;
            string why = lowerHeld || upperHeld ? "one lift stands" : loops.Part ? "one lift is about to stand" : loops.State == SeamState.Open ? "out of step" : null;
            if (StationStands(seam.LowerBase) && StationStands(seam.Top) && StationStands(seam.Base) && StationStands(upper.m_TopStation))
            {
                turned = loops.Step(dt, lowerHeld, upperHeld, ClockOf(lower, timeS), ClockOf(upper, timeS));
            }
            else
            {
                // Bulldozed in this frame: the cabins of the half that stays turn at once
                turned = loops.Stop(ClockOf(upper, timeS));
                why = "a station is gone";
                RequestImmediateRebuild("mid station gone");
            }
            if (loops.Changed)
            {
                loops.Changed = false;
                m_MoverArraysDirty = true;
                WheelBuilds++;   // the sounds read the cabins' places again
            }
            if (turned)
            {
                PoseAgain(lower);
                PoseAgain(upper);
                LogSeam(seam, loops.State == SeamState.Open ? null : why);
                if (loops.State != SeamState.Open)
                {
                    m_HoldPollFrame = uint.MaxValue;   // the lift that waited for this stops in the next frame
                    HoldRiders()?.SeamClosed(seam.LowerBase, seam.Base);
                }
            }
            if (loops.State != SeamState.Open || lowerHeld != upperHeld)
                return;
            loops.Crossings(ClockOf(lower, timeS), ClockOf(upper, timeS), m_CrossedCabins);
            for (int i = 0; i < m_CrossedCabins.Count; i++)
            {
                (int a, int b) = m_CrossedCabins[i];
                m_SeamCrossings++;
                HoldRiders()?.CrossSeam(lower.m_Chairs[a], upper.m_Chairs[b], seam.LowerBase, seam.Base);
                (m_NumberPlates ??= World.GetExistingSystemManaged<ChairNumberSystem>())
                    ?.Swap(m_LoopCache.m_Loops.IndexOf(lower), a, lower.m_Chairs[a], m_LoopCache.m_Loops.IndexOf(upper), b, upper.m_Chairs[b]);
            }
        }

        private bool StationStands(Entity e) => EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);

        /// <summary>A lift that stands writes no poses, so a cabin whose way changed needs one.</summary>
        private void PoseAgain(LiftLoopCache.Loop loop)
        {
            if (TryHeld(loop, out LoopHold hold))
                hold.PoseDirty = hold.TagBounds = true;
        }

        private static void LogSeam(Seam seam, string why) =>
            Mod.Log.Info($"{nameof(ChairPinSystem)} [mid station] {SkiLog.Ent(seam.Base)}: the cabins " +
                         (seam.Loops.State == SeamState.Open ? "run through" : "turn at both stations") + (why != null ? " (" + why + ")" : string.Empty) +
                         HoldInv($", {seam.Loops.Lower.m_NominalMps:F2} and {seam.Loops.Upper.m_NominalMps:F2} m/s"));

        // ================================================================ readers

        /// <summary>A guest in this cabin can stay seated from the lift that ends or starts at <paramref name="from"/> to the one at
        /// <paramref name="to"/>, the other half of its mid station: cabins run through, and the seam is still ahead.</summary>
        internal bool SeamAhead(Entity cabin, Entity from, Entity to)
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                Seam seam = m_Seams[i];
                bool up = seam.Top == from && seam.Base == to;
                if (!up && !(seam.Base == from && seam.Top == to))
                    continue;
                if (seam.Loops.State != SeamState.Open || seam.Loops.Part)
                    return false;
                return Ahead(seam, up, cabin);
            }
            return false;
        }

        private bool Ahead(Seam seam, bool lower, Entity cabin)
        {
            LiftLoopCache.Loop loop = lower ? seam.Loops.Lower : seam.Loops.Upper;
            int c = loop.m_Chairs.IndexOf(cabin);
            double ahead = c < 0 ? -1.0 : seam.Loops.AheadM(lower, c, ClockOf(loop, m_LastMoveTimeS));
            return ahead > 0.0 && ahead < SeamAheadM;
        }

        /// <summary>The cabin is still on its way to an open seam. It stays so while the seam waits to close: no cabin is caught between.</summary>
        internal bool SeamStillAhead(Entity cabin)
        {
            for (int i = 0; i < m_Seams.Count; i++)
                if (m_Seams[i].Loops.State == SeamState.Open && (Ahead(m_Seams[i], true, cabin) || Ahead(m_Seams[i], false, cabin)))
                    return true;
            return false;
        }

        /// <summary>This cabin of an upper lift came over the seam and is not past the base station yet, however long it stood there.</summary>
        internal bool SeamJustBehind(Entity cabin)
        {
            for (int i = 0; i < m_Seams.Count; i++)
            {
                LiftLoopCache.Loop upper = m_Seams[i].Loops.Upper;
                int c = upper.m_Chairs.IndexOf(cabin);
                if (c >= 0)
                    return m_Seams[i].Loops.SinceM(false, c, ClockOf(upper, m_LastMoveTimeS)) < SeamAheadM;
            }
            return false;
        }

        /// <summary>The loop on the other side of this loop's mid station, or -1. Their cabins are numbered together.</summary>
        internal int NumberPartner(int loop, out bool lower)
        {
            lower = false;
            for (int i = 0; i < m_Seams.Count; i++)
            {
                LiftLoopSeam loops = m_Seams[i].Loops;
                lower = loops.Lower == m_LoopCache.m_Loops[loop];
                if (lower || loops.Upper == m_LoopCache.m_Loops[loop])
                    return m_LoopCache.m_Loops.IndexOf(lower ? loops.Upper : loops.Lower);
            }
            return -1;
        }

        internal void JoinedPlaces(int lowerLoop, List<double> into)
        {
            LiftLoopSeam loops = m_Seams.Find(s => s.Loops.Lower == m_LoopCache.m_Loops[lowerLoop]).Loops;
            loops.JoinedPlaces(ClockOf(loops.Lower, TimeS()), ClockOf(loops.Upper, TimeS()), into);
        }

        /// <summary>The test bridge's reader and switch, by reflection: "off" makes the cabins turn until the next load, "on" ends that, anything else
        /// reads. Answers what each mid station does and where to put the camera.</summary>
        internal string DevSeam(string action)
        {
            if (action == "on" || action == "off")
            {
                m_SeamsOff = action == "off";
                RequestImmediateRebuild("mid station test " + action);
            }
            var text = new StringBuilder(m_SeamsOff ? "off\n" : "on\n");
            foreach (string why in m_SeamWhy)
                text.Append("a mid station where the cabins turn: ").Append(why).Append('\n');
            double now = TimeS();
            foreach (Seam seam in m_Seams)
            {
                LiftLoopSeam loops = seam.Loops;
                float3 c = 0.5f * (loops.Up + loops.Down), side = math.normalizesafe(loops.Up - loops.Down, new float3(1f, 0f, 0f));
                text.Append(SkiLog.Ent(seam.Base)).Append(": ").Append(loops.State)
                    .Append(HoldInv($", a cabin every {loops.LowerPitch / loops.Lower.m_NominalMps:F2} s, {loops.Lower.m_SpeedMps:F3} and {loops.Upper.m_SpeedMps:F3} m/s, "))
                    .Append(HoldInv($"pitch {loops.LowerPitch:F2} and {loops.UpperPitch:F2} m, out of step by {loops.BehindM(ClockOf(loops.Lower, now), ClockOf(loops.Upper, now)):F4} m, "))
                    .Append("stands ").Append(SeamHeld(loops.Lower) ? "1" : "0").Append(SeamHeld(loops.Upper) ? "1" : "0").Append(", ")
                    .Append(m_SeamCrossings).Append(" cabins crossed, ").Append(HoldRiders()?.ThroughText() ?? "no riders").Append(HoldInv($", seam at ({c.x:F1}, {c.y:F1}, {c.z:F1})\n"));
                Camera(text, "side", loops.Up + side * 14f - new float3(0f, 1f, 0f), loops.Up - new float3(0f, 2f, 0f));
                Camera(text, "side, close", loops.Up + side * 6f - new float3(0f, 1.5f, 0f), loops.Up - new float3(0f, 2f, 0f));
                Camera(text, "along the line, from below", c - loops.Axis * 45f + new float3(0f, 6f, 0f), c - new float3(0f, 2f, 0f));
                Camera(text, "from above", c + side * 22f - loops.Axis * 8f + new float3(0f, 26f, 0f), c);
            }
            return text.ToString();
        }

        /// <summary>One camera spot in the form of the bridge's op pm.</summary>
        private static void Camera(StringBuilder text, string name, float3 from, float3 at) =>
            text.Append("  ").Append(name).Append(HoldInv($": cam {{x: {from.x:F1}, y: {from.y:F1}, z: {from.z:F1}, at: [{at.x:F1}, {at.y:F1}, {at.z:F1}]}}\n"));
    }
}
