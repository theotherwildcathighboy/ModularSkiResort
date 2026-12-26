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
    /// <summary>One guest on a vehicle of ours, as it was before the save. Entities are SkiFaultBook.Key values, 0 = none.</summary>
    internal struct SafeSaveGuest
    {
        public long Body, Vehicle, Citizen;
        public uint BodyFlags, SeatFlags;             // in the running city
        public uint SavedBodyFlags, SavedSeatFlags;   // in the save
        public bool Cart, Engaged;                    // the vehicle and the citizen had their tag
    }

    internal interface ISafeSaveCity
    {
        void Read(List<SafeSaveGuest> into);
        void SetFlags(long body, uint bodyFlags, uint seatFlags);
        void TakeTags(List<long> vehicles, List<long> citizens);
        void GiveTags(List<long> vehicles, List<long> citizens);

        /// <summary>True when the guest reads as before the save, or its creature is gone.</summary>
        bool IsAsBefore(in SafeSaveGuest guest);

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
            m_Guests.Clear();
            m_Vehicles.Clear();
            m_Citizens.Clear();
            if (Off || Pending)
                return;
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
                    city.SetFlags(g.Body, g.SavedBodyFlags, g.SavedSeatFlags);
                city.TakeTags(m_Vehicles, m_Citizens);
            }
            catch (Exception e)
            {
                Fault(city, "guests on the hill are saved as before 1.2", e);
                PutBack(city);
            }
        }

        /// <summary>Right after the game wrote the city, and before each simulation frame while something is still pending.</summary>
        public void PutBack(ISafeSaveCity city)
        {
            if (!Pending)
                return;
            Exception first = null;
            try
            {
                city.GiveTags(m_Vehicles, m_Citizens);
            }
            catch (Exception e)
            {
                first = e;
            }
            int wrong = 0;
            foreach (SafeSaveGuest g in m_Guests)
            {
                try
                {
                    if (city.IsAsBefore(g))
                        continue;
                    city.SetFlags(g.Body, g.BodyFlags, g.SeatFlags);
                    if (city.IsAsBefore(g))
                        continue;
                    GiveOne(city, g);
                    if (!city.IsAsBefore(g))
                        wrong++;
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

        private void GiveOne(ISafeSaveCity city, in SafeSaveGuest g)
        {
            m_One.Clear();
            if (g.Cart)
            {
                m_One.Add(g.Vehicle);
                city.GiveTags(m_One, m_None);
                m_One.Clear();
            }
            if (g.Engaged)
            {
                m_One.Add(g.Citizen);
                city.GiveTags(m_None, m_One);
            }
        }

        private void Fault(ISafeSaveCity city, string consequence, Exception e)
        {
            Off = true;
            city.Error(consequence, e);
        }
    }
}
