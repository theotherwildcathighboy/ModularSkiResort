// tools/testbridge/PerfAbRules.cs - the short on/off alternation of `perf abStart` (TestBridgeSystem.PerfAb.cs): which half runs which
// state, and what each half cost. Pure file: System and System.Collections.Generic only (tests/ResortBatch links it: PerfAbTests).
using System;
using System.Collections.Generic;

namespace SkiTestBridge
{
    /// <summary>One half of a pair: the mod's systems on or off for a fixed number of simulation steps.</summary>
    public sealed class PerfAbHalf
    {
        public int Index;
        public bool On;
        public bool OffSpeed;              // a frame of it did not run at the asked speed (a pause, a popup)
        public double GuardMs, EarlyMs, LateMs, MaxMs;
        public int GuardSteps, EarlySteps, LateSteps;
        public int Frames;                 // after the guard
        public int CutFrames;              // of those, frames with fewer steps than FullSteps
        public int MinLead = -1;           // the shortest pathfinding lead of those frames, in steps; -1 = no request was pending
        public int MaxRequests;
        public int FirstFrame, EndFrame;   // the half's range in the caller's frame arrays, guard included
    }

    /// <summary>Splits a run of frames into halves of equal step counts. The halves lie on a fixed grid of simulation steps, so a slow half
    /// takes longer but never covers more steps. The first steps of every half, on or off, are its guard and count apart.</summary>
    public sealed class PerfAbRun
    {
        public const int FullSteps = 6;    // steps per frame at speed 3 when nothing cuts them
        public const int ShortLead = 44;   // under it the game cuts steps: round(speed x 2 x lead / 48)

        private readonly int m_HalfSteps, m_GuardSteps;
        private readonly float m_Speed;
        private readonly bool[] m_OnFirst;
        private readonly uint m_Start;
        private uint m_Last;
        private int m_Frame;
        private PerfAbHalf m_Now;

        public List<PerfAbHalf> Done { get; } = new List<PerfAbHalf>();
        public bool Finished => Done.Count >= 2 * m_OnFirst.Length;
        /// <summary>The state the mod's systems must have from now on. On again when the run is over.</summary>
        public bool WantOn => Finished || StateOf(Done.Count);

        public PerfAbRun(int halfSteps, int guardSteps, int pairs, int seed, uint startStep, float speed, bool mirror = false)
        {
            if (guardSteps < 0 || halfSteps < guardSteps + 2 * FullSteps || pairs < 1)
                throw new ArgumentException($"perf abStart: half {halfSteps}, guard {guardSteps}, pairs {pairs}");
            m_HalfSteps = halfSteps;
            m_GuardSteps = guardSteps;
            m_Speed = speed;
            m_Start = m_Last = startStep;
            m_OnFirst = OnFirst(pairs, seed, mirror);
            m_Now = new PerfAbHalf { On = WantOn };
        }

        /// <summary>For each pair, whether its on half comes first: random, but two of every four. A fixed order would put the same half on
        /// every run of a vanilla system whose interval is a multiple of the pair. mirror: the opposite order of the same seed, for a second game
        /// over the same steps; a slow moment of the city then falls once on each state.</summary>
        public static bool[] OnFirst(int pairs, int seed, bool mirror = false)
        {
            bool[] order = new bool[pairs];
            uint state = unchecked((uint)seed * 2654435761u + 1u);
            bool[] four = { true, true, false, false };
            for (int at = 0; at < pairs; at++)
            {
                int k = at % 4;
                int left = 4 - k;
                state = unchecked(state * 1664525u + 1013904223u);
                int pick = k + (int)((state >> 16) % (uint)left);
                (four[k], four[pick]) = (four[pick], four[k]);
                order[at] = four[k] != mirror;
            }
            return order;
        }

        private bool StateOf(int half) => m_OnFirst[half / 2] == (half % 2 == 0);

        /// <summary>One frame: <paramref name="ms"/> long, up to simulation step <paramref name="step"/>. <paramref name="lead"/> and
        /// <paramref name="requests"/> are the pathfinding state its steps were planned with. Returns true when a half ended with it.</summary>
        public bool Add(uint step, double ms, int lead, int requests, float speed)
        {
            if (Finished)
                return false;
            int steps = (int)(step - m_Last);
            long offset = (long)(m_Last - m_Start) - (long)Done.Count * m_HalfSteps;
            m_Last = step;
            m_Frame++;
            if (Math.Abs(speed - m_Speed) > 0.01f)
                m_Now.OffSpeed = true;
            if (offset < m_GuardSteps)
            {
                m_Now.GuardMs += ms;
                m_Now.GuardSteps += steps;
            }
            else
            {
                if (offset < m_GuardSteps + (m_HalfSteps - m_GuardSteps) / 2)
                {
                    m_Now.EarlyMs += ms;
                    m_Now.EarlySteps += steps;
                }
                else
                {
                    m_Now.LateMs += ms;
                    m_Now.LateSteps += steps;
                }
                m_Now.Frames++;
                if (steps < FullSteps)
                    m_Now.CutFrames++;
                if (lead >= 0 && (m_Now.MinLead < 0 || lead < m_Now.MinLead))
                    m_Now.MinLead = lead;
                m_Now.MaxRequests = Math.Max(m_Now.MaxRequests, requests);
                m_Now.MaxMs = Math.Max(m_Now.MaxMs, ms);
            }
            if ((long)(step - m_Start) < (long)(Done.Count + 1) * m_HalfSteps)
                return false;
            m_Now.EndFrame = m_Frame;
            Done.Add(m_Now);
            if (!Finished)
                m_Now = new PerfAbHalf { Index = Done.Count, On = WantOn, FirstFrame = m_Frame };
            return true;
        }

        /// <summary>The lead SimulationSystem.OnUpdate cuts the steps by (1.7.0f1 :231-245): steps until the first pending path result is
        /// due. Under about 44 of its 48 a frame at speed 3 gets fewer than six steps. -1 when nothing is pending, 0 when it is overdue.</summary>
        public static int Lead(uint pendingFrame, uint step)
            => pendingFrame == uint.MaxValue ? -1 : Math.Max(0, unchecked((int)(pendingFrame - step - 1)));
    }
}
