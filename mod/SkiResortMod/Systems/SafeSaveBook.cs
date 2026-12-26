// SafeSaveBook: the order of a safe save. Guests on the hill are written into the save as getting off, so the game can end their visit
// when this mod is gone, and the running city gets every value back right after. Rules: what a guest had is noted before the first change;
// the way back runs after a fault at any step and checks each guest; what is still wrong is tried again before the next simulation frame.
// One fault turns the safe save off for the rest of the session, and only it: saves are then written as before 1.2.
// Pure (tests/ResortBatch links it with a small city). SafeSaveSystem does the work behind ISafeSaveCity.
// Engine notes: EngineNotes/SafeSaveSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What a save changes on a guest's creature. The path state and the blocker are whole values, the two others are flags.</summary>
    internal struct SafeSaveValues : IEquatable<SafeSaveValues>
    {
        public uint BodyFlags, SeatFlags, PathState, BlockerKind;
        public long Blocker;

        public bool Equals(SafeSaveValues o) => BodyFlags == o.BodyFlags && SeatFlags == o.SeatFlags && PathState == o.PathState &&
                                                BlockerKind == o.BlockerKind && Blocker == o.Blocker;
    }

    /// <summary>One guest on a vehicle of ours, as it was before the save. Entities are SkiFaultBook.Key values, 0 = none.</summary>
    internal struct SafeSaveGuest
    {
        public long Body, Vehicle, Citizen;
        public SafeSaveValues Was, Saved;   // in the running city, in the save
        public bool Cart, Engaged;          // the vehicle and the citizen had their tag
    }

    internal interface ISafeSaveCity
    {
        void Read(List<SafeSaveGuest> into);
        void Write(long body, in SafeSaveValues values);
        void TakeTags(List<long> vehicles, List<long> citizens);
        void GiveTags(List<long> vehicles, List<long> citizens);

        /// <summary>The guest's values and tags now (a tag whose entity is gone counts as there). False when the creature is gone, is on no
        /// vehicle, or is already on its way out of one.</summary>
        bool Now(in SafeSaveGuest guest, out SafeSaveValues now, out long vehicle, out bool cart, out bool engaged);

        void Error(string consequence, Exception e);
    }

    internal sealed class SafeSaveBook
    {
        /// <summary>Tries of the way back (one per frame) before the rider system's own checks are left to it.</summary>
        internal const int MaxTries = 60;

        private readonly List<SafeSaveGuest> m_Guests = new List<SafeSaveGuest>();
        private readonly List<long> m_Vehicles = new List<long>(), m_Citizens = new List<long>();
        private readonly List<long> m_One = new List<long>(1), m_None = new List<long>(0);
        private readonly HashSet<long> m_Seen = new HashSet<long>();
        private int m_Tries;

        /// <summary>A fault turned the safe save off for the session.</summary>
        public bool Off { get; internal set; }

        /// <summary>The city holds changes that are not back yet.</summary>
        public bool Pending { get; private set; }

        public int Guests => m_Guests.Count;
        public int Vehicles => m_Vehicles.Count;
        public int Citizens => m_Citizens.Count;

        /// <summary>Right before the game writes the city.</summary>
        public void Mark(ISafeSaveCity city)
        {
            PutBack(city);
            if (Off || Pending)
                return;   // the notes stay: they are the way back of an earlier save
            m_Guests.Clear();
            m_Vehicles.Clear();
            m_Citizens.Clear();
            try
            {
                city.Read(m_Guests);
                m_Seen.Clear();
                foreach (SafeSaveGuest g in m_Guests)
                {
                    if (g.Cart && m_Seen.Add(g.Vehicle))   // a chair holds more than one guest
                        m_Vehicles.Add(g.Vehicle);
                    if (g.Engaged && m_Seen.Add(g.Citizen))
                        m_Citizens.Add(g.Citizen);
                }
                if (m_Guests.Count == 0)
                    return;
                m_Tries = 0;
                Pending = true;   // before the first change
                foreach (SafeSaveGuest g in m_Guests)
                    city.Write(g.Body, g.Saved);
                city.TakeTags(m_Vehicles, m_Citizens);
            }
            catch (Exception e)
            {
                Fault(city, "guests on the hill are saved as before 1.2", e);
                PutBack(city);
            }
        }

        /// <summary>Right after the game wrote the city, and before each simulation frame while something is still pending. The first try gives
        /// all tags at once. The city may have moved on before a later one, so that one touches only guests who are still wrong.</summary>
        public void PutBack(ISafeSaveCity city)
        {
            if (!Pending)
                return;
            Exception first = null;
            if (m_Tries == 0)
            {
                try
                {
                    city.GiveTags(m_Vehicles, m_Citizens);
                }
                catch (Exception e)
                {
                    first = e;
                }
            }
            int wrong = 0;
            foreach (SafeSaveGuest g in m_Guests)
            {
                try
                {
                    SetBack(city, g);
                }
                catch (Exception e)
                {
                    first ??= e;
                    wrong++;   // the next guest still gets its values back
                }
            }
            m_Tries++;
            Pending = wrong > 0 && m_Tries < MaxTries;
            if (first != null || wrong > 0)
                Fault(city, $"{wrong} of {m_Guests.Count} guests are not back in their seats after try {m_Tries}", first);
        }

        /// <summary>Takes what the save left on the guest off again. A guest who left the seat it had stays as it is.</summary>
        private void SetBack(ISafeSaveCity city, in SafeSaveGuest g)
        {
            if (!city.Now(g, out SafeSaveValues now, out long vehicle, out bool cart, out bool engaged) || vehicle != g.Vehicle)
                return;
            SafeSaveValues back = Back(now, g);
            if (!back.Equals(now))
                city.Write(g.Body, back);
            if (g.Cart && !cart)
                Give(city, g.Vehicle, 0);
            if (g.Engaged && !engaged)
                Give(city, 0, g.Citizen);
        }

        /// <summary>The values now, with what the save changed set back. A flag that the save did not change keeps its value now, and so does
        /// a path or a blocker that was written since.</summary>
        internal static SafeSaveValues Back(in SafeSaveValues now, in SafeSaveGuest g)
        {
            SafeSaveValues v = now;
            v.BodyFlags = Bits(now.BodyFlags, g.Was.BodyFlags, g.Saved.BodyFlags);
            v.SeatFlags = Bits(now.SeatFlags, g.Was.SeatFlags, g.Saved.SeatFlags);
            if (now.PathState == g.Saved.PathState)
                v.PathState = g.Was.PathState;
            if (now.Blocker == g.Saved.Blocker && now.BlockerKind == g.Saved.BlockerKind)
            {
                v.Blocker = g.Was.Blocker;
                v.BlockerKind = g.Was.BlockerKind;
            }
            return v;
        }

        private static uint Bits(uint now, uint was, uint saved) => (now & ~(was ^ saved)) | (was & (was ^ saved));

        private void Give(ISafeSaveCity city, long vehicle, long citizen)
        {
            m_One.Clear();
            m_One.Add(vehicle != 0 ? vehicle : citizen);
            city.GiveTags(vehicle != 0 ? m_One : m_None, vehicle != 0 ? m_None : m_One);
        }

        private void Fault(ISafeSaveCity city, string consequence, Exception e)
        {
            Off = true;
            city.Error(consequence, e);
        }
    }
}
