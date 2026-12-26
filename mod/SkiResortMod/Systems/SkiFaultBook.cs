// SkiFaultBook: what happens after our own code threw while it moved one skier or ran one lift. The person comes out alone and is not
// taken again this load; a lift loses its riders and is not run again this load. A person that fails twice, or MaxPerDay faults of one
// part in a game day, are no single bad skier: the caller then makes the full stop. After a full stop skiing tries once more
// (RetryAfterFrames), after a second one it stays off until the next load. Every fault writes one line with its stack.
// Pure and main thread only: SkiRiderSystem does the work behind IFaultHill, tests/ResortBatch links this file with a small hill.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>Whose code failed. Each part has its own faults of the day and its own full stop: Riders = the lines, the lifts and the
    /// intake, Skiers = the way down, Lunch = the lodge.</summary>
    internal enum FaultPart : byte { Riders = 0, Skiers = 1, Lunch = 2, Count = 3 }

    /// <summary>What the player is told (HubProblemInput.SkiingOff, the hub row's Detail). APPEND ONLY.</summary>
    internal enum SkiingOff : byte { On = 0, AllForNow = 1, AllThisLoad = 2, TrailsForNow = 3, TrailsThisLoad = 4 }

    /// <summary>What the book asks of the rider system. Persons and lifts are SkiFaultBook.Key values. Free and FreeLift may throw.</summary>
    internal interface IFaultHill
    {
        /// <summary>The vanilla release of this person, wherever it is in custody (nothing when it is in none).</summary>
        void Free(long person);

        /// <summary>Forgets the person in every table without touching its creature.</summary>
        void Drop(long person);

        /// <summary>The custody heal releases this one person at its next pass.</summary>
        void LeaveToHeal(long person);

        /// <summary>The lift leaves the running lifts, its riders and its line are released.</summary>
        void FreeLift(long lift);

        void Error(string line);
    }

    internal sealed class SkiFaultBook
    {
        internal const int MaxPerDay = 5;
        internal const uint DayFrames = 262144u;                 // TimeSystem.kTicksPerDay
        internal const uint RetryAfterFrames = DayFrames / 4u;   // 6 game hours
        internal const uint RetryCheckFrames = 4096u;            // a retry that had to wait asks again after this
        internal const int Retries = 1;

        private struct PartState
        {
            public bool Stopped;
            public uint AskAt;
            public int Stops;
        }

        private readonly HashSet<long> m_Bodies = new HashSet<long>();
        private readonly HashSet<long> m_Citizens = new HashSet<long>();
        private readonly HashSet<long> m_Lifts = new HashSet<long>();
        private readonly List<uint>[] m_When;
        private readonly PartState[] m_Parts = new PartState[(int)FaultPart.Count];
        private readonly HashSet<string> m_Seen = new HashSet<string>();
        private Exception m_Passed;   // the fault a full stop answers: the guards around it pass it on

        internal SkiFaultBook()
        {
            m_When = new List<uint>[(int)FaultPart.Count];
            for (int i = 0; i < m_When.Length; i++)
                m_When[i] = new List<uint>();
        }

        internal static long Key(int index, int version) => ((long)index << 32) | (uint)version;
        internal static int IndexOf(long key) => (int)(key >> 32);
        internal static int VersionOf(long key) => unchecked((int)key);

        internal int PersonsOut => m_Bodies.Count;
        internal int LiftsOut => m_Lifts.Count;

        internal void OnLoad()
        {
            m_Bodies.Clear();
            m_Citizens.Clear();
            m_Lifts.Clear();
            m_Seen.Clear();
            foreach (List<uint> when in m_When)
                when.Clear();
            Array.Clear(m_Parts, 0, m_Parts.Length);
            m_Passed = null;
        }

        /// <summary>This person failed in this load: custody never takes it again. By its creature or its citizen (0 = none), so a new
        /// creature of the same citizen stays out too.</summary>
        internal bool IsOut(long body, long citizen) =>
            m_Bodies.Count > 0 && (m_Bodies.Contains(body) || (citizen != 0L && m_Citizens.Contains(citizen)));

        internal bool IsLiftOut(long lift) => m_Lifts.Count > 0 && m_Lifts.Contains(lift);

        /// <summary>A guard caught <paramref name="e"/> while it worked on this person. The person is out of custody afterwards in every
        /// case: released, or when the release throws too, forgotten and left to the heal. True: everybody else goes on. False: this is no
        /// single bad skier, the caller makes the full stop and logs <paramref name="e"/> there. Never throws.</summary>
        internal bool PutOut(FaultPart part, long body, long citizen, string site, Exception e, uint now, IFaultHill hill)
        {
            if (ReferenceEquals(e, m_Passed))
                return false;   // an inner guard already passed it on, the person is out
            bool again = IsOut(body, citizen);
            m_Bodies.Add(body);
            if (citizen != 0L)
                m_Citizens.Add(citizen);
            int today = Note(part, now);
            string who = $"guest {IndexOf(body)}:{VersionOf(body)}";
            bool alone = !again && today < MaxPerDay;
            if (alone)
                hill.Error(ErrorLatch.Line(Tag(part), $" at \"{site}\": {who} leaves the ski area on foot and is not taken again until the next load, " +
                                                      $"everybody else goes on ({today} of {MaxPerDay} in this game day, then {StopText(part)})", e));
            else
                m_Passed = e;
            Exception second = Out(body, hill);
            if (second != null)
                hill.Error(ErrorLatch.Line(Tag(part), $" at \"{site}\", in the release of {who}: the custody heal releases it at its next pass", second));
            return alone;
        }

        /// <summary>A guard caught <paramref name="e"/> in work that belongs to one lift. True: the lift is out and the others go on.
        /// False: the caller makes the full stop. Never throws.</summary>
        internal bool PutLiftOut(long lift, string site, Exception e, uint now, IFaultHill hill)
        {
            if (ReferenceEquals(e, m_Passed))
                return false;
            bool again = !m_Lifts.Add(lift);
            int today = Note(FaultPart.Riders, now);
            if (again || today >= MaxPerDay)
            {
                m_Passed = e;
                return false;
            }
            hill.Error(ErrorLatch.Line(Tag(FaultPart.Riders), $" at \"{site}\": the lift at station {IndexOf(lift)}:{VersionOf(lift)} takes no guests until the " +
                                                              $"next load, the other lifts go on ({today} of {MaxPerDay} in this game day, then {StopText(FaultPart.Riders)})", e));
            try
            {
                hill.FreeLift(lift);
            }
            catch (Exception second)
            {
                m_Passed = e;   // its riders are still held: only the full release is safe now
                hill.Error(ErrorLatch.Line(Tag(FaultPart.Riders), $" at \"{site}\", in the release of that lift's riders", second));
                return false;
            }
            return true;
        }

        /// <summary>One person released with the book's double net: the full release and FreeLift use it too. Null, or what the release
        /// threw (the person is then with the heal). Never throws.</summary>
        internal static Exception Out(long body, IFaultHill hill)
        {
            Exception failed = null;
            try
            {
                hill.Free(body);
                return null;
            }
            catch (Exception e)
            {
                failed = e;
            }
            try
            {
                hill.Drop(body);
            }
            catch (Exception)
            {
                // the tables check each rider again at every use (RiderLive), the heal below is what frees the person
            }
            try
            {
                hill.LeaveToHeal(body);
            }
            catch (Exception)
            {
                // no heal in this world: its next load pass releases the person
            }
            return failed;
        }

        /// <summary>For a guard that can meet the same fault in every pass: true the first time this load for this fault and stack.</summary>
        internal bool FirstTime(Exception e) => m_Seen.Add(e.ToString());

        private int Note(FaultPart part, uint now)
        {
            List<uint> when = m_When[(int)part];
            when.RemoveAll(at => unchecked(now - at) >= DayFrames);
            when.Add(now);
            return when.Count;
        }

        // ---------------------------------------------------------------- the full stop and the one retry

        internal bool Stopped(FaultPart part) => m_Parts[(int)part].Stopped;

        /// <summary>The caller stops this part now. The text says what comes next.</summary>
        internal string Stop(FaultPart part, uint now)
        {
            ref PartState p = ref m_Parts[(int)part];
            p.Stopped = true;
            p.Stops++;
            p.AskAt = unchecked(now + RetryAfterFrames);
            m_Passed = null;
            return p.Stops <= Retries ? $"tries again in {RetryAfterFrames / (DayFrames / 24u)} game hours" : "off until the next load";
        }

        /// <summary>A stopped part may ask now whether it can start again.</summary>
        internal bool RetryDue(FaultPart part, uint now)
        {
            PartState p = m_Parts[(int)part];
            return p.Stopped && p.Stops <= Retries && unchecked((int)(now - p.AskAt)) >= 0;
        }

        /// <summary>The answer to RetryDue: <paramref name="clear"/> = nobody is left in custody of the part. True: it starts now.</summary>
        internal bool Retry(FaultPart part, uint now, bool clear)
        {
            if (!RetryDue(part, now))
                return false;
            ref PartState p = ref m_Parts[(int)part];
            if (!clear)
            {
                p.AskAt = unchecked(now + RetryCheckFrames);
                return false;
            }
            p.Stopped = false;
            m_When[(int)part].Clear();
            return true;
        }

        internal SkiingOff State
        {
            get
            {
                PartState all = m_Parts[(int)FaultPart.Riders], trails = m_Parts[(int)FaultPart.Skiers];
                if (all.Stopped)
                    return all.Stops <= Retries ? SkiingOff.AllForNow : SkiingOff.AllThisLoad;
                if (trails.Stopped)
                    return trails.Stops <= Retries ? SkiingOff.TrailsForNow : SkiingOff.TrailsThisLoad;
                return SkiingOff.On;
            }
        }

        private static string Tag(FaultPart part) => part == FaultPart.Skiers ? "Skiers [fault]" : part == FaultPart.Lunch ? "Riders [lunch fault]" : "Riders [fault]";

        private static string StopText(FaultPart part) => part == FaultPart.Lunch ? "the lunch break ends" : "everybody is released";
    }
}
