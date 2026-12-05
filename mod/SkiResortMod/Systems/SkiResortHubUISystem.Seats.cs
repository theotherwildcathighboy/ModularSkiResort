// SkiResortHubUISystem, the lodge seats binding (contract 80; 82 added lunchLink / lunches / lunchOn from the lunch break, T351b, 1.1 T345b, docs/research/1.1/T345-DESIGN.md).
//   `lodgeSeats` (bindings.ts LodgeSeatRow): every active own lodge of every area (road lodges and roadless ones; merged buildings are not
//            listed), its seats and the people inside as vanilla counts them (the info panel's Park visitors row), the skiers at lunch among
//            them, the fullest moment of the ledger day and the park visitor counter's visitors per month. The numbers come from the existing
//            lunch share job (SkiDayLunchShareSystem.TryGetSeat): this system reads a dictionary, never a vanilla component, so it adds no
//            sync point. r9 (test slot 3 H): while the simulation is paused, SkiDayLunchShareSystem.FreshenWhilePaused re-reads the people
//            inside with the info panel's own call, so the fold equals the panel exactly (running, it is the last pass's count). Panel
//            binding, no Demand: built only while observed (the Guests view). Rows rebuild when the attraction snapshot, the lodge numbers
//            or the lunch revision moved, at most once per SkiDayRefreshFrames (a moved paused read rebuilds at once), and push only when
//            the content changed.
//            A rename pushes at once (PollLodgeNames walks these rows too). Nothing saved.
// One shape per TypeBegin: every row writes every field ("one-shape crash", PIPELINE).

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private readonly ArrayPush m_LodgeSeatsPush = new ArrayPush("lodgeSeats");   // contract 80
        private RawValueBinding m_LodgeSeats;
        private SkiDayLunchShareSystem m_Lunch;
        private List<LodgeSeatRowData> m_LodgeSeatRows = new List<LodgeSeatRowData>(8);
        private List<LodgeSeatRowData> m_LodgeSeatScratch = new List<LodgeSeatRowData>(8);
        private readonly List<Entity> m_LodgeSeatSigns = new List<Entity>(4);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_LodgeSeatInfo = new List<SkiResortAttractivenessSystem.LodgeInfo>(4);
        private readonly HashSet<Entity> m_LodgeSeatSeen = new HashSet<Entity>();
        private int m_LodgeSeatSigAttract = int.MinValue, m_LodgeSeatSigNumbers = int.MinValue, m_LodgeSeatSigLunch = int.MinValue,
                    m_LodgeSeatSigView = int.MinValue, m_LodgeSeatFrames, m_LodgeSeatRevision;
        private bool m_LodgeSeatSigLunchOn;
        private bool m_LodgeSeatSigSinceLoad;

        /// <summary>One bindings.ts LodgeSeatRow.</summary>
        private struct LodgeSeatRowData
        {
            public Entity Sign, Lodge;
            public string Item;
            public int Number;       // LodgeNumberSystem.ShownNumberOf: 0 = the only lodge of its tier in the area
            public string RawName;   // NameSystem's string for the lodge (the poll compares it). null = no custom name
            public string Name;      // LodgeNumberRule.DisplayName(RawName): null = none
            public bool Road;        // takes arrivals (SkiLodgeParkingSystem.IsRoadLodge)
            public int Seats;        // vanilla capacity, -1 = none
            public int Inside;       // vanilla present count after the trim, -1 = not read yet
            public int Skiers;       // lunch skiers kept inside, -1 = unknown
            public int Fullest;      // the day's peak of Inside, -1 = none yet
            public int FullestMin;   // minute of the day of that peak, -1 = none
            public bool SinceLoad;   // the ledger day began before the load
            public int PerMonth;     // vanilla visitors per month (the district panel's formula), -1 = no counter
            public bool LunchLink;   // T351b: a lift station of the lodge's ski area is within reach (SkiRiderSystem.LunchLinked)
            public int Lunches;      // T351b: lunches started here today (memory only: since the load on the load's day)
            public bool LunchOn;     // T351b: the Options switch Lunch break is on (SkiRiderSystem.LunchSwitchOn)

            public bool SameAs(in LodgeSeatRowData o) =>
                Sign == o.Sign && Lodge == o.Lodge && Item == o.Item && Number == o.Number && string.Equals(Name, o.Name, StringComparison.Ordinal) &&
                Road == o.Road && Seats == o.Seats && Inside == o.Inside && Skiers == o.Skiers && Fullest == o.Fullest &&
                FullestMin == o.FullestMin && SinceLoad == o.SinceLoad && PerMonth == o.PerMonth && LunchLink == o.LunchLink && Lunches == o.Lunches &&
                LunchOn == o.LunchOn;
        }

        /// <summary>OnCreate: the lunch system that owns the numbers.</summary>
        private void InitLodgeSeats()
        {
            m_Lunch = World.GetOrCreateSystemManaged<SkiDayLunchShareSystem>();
        }

        /// <summary>A load: no rows known, a fresh push.</summary>
        private void ResetLodgeSeats()
        {
            m_LodgeSeatsPush.Reset();
            m_LodgeSeatRows.Clear();
            m_LodgeSeatSigAttract = m_LodgeSeatSigNumbers = m_LodgeSeatSigLunch = m_LodgeSeatSigView = int.MinValue;
            m_LodgeSeatFrames = 0;
            m_LodgeSeatRevision++;
        }

        /// <summary>OnUpdate: rebuilds the rows while the Guests view observes them, then pushes (PushArray dedups by revision).</summary>
        private void PushLodgeSeats()
        {
            bool active = m_LodgeSeats.active;
            if (active)
                RefreshLodgeSeats();
            PushArray(m_LodgeSeatsPush, active, m_LodgeSeatRevision, m_LodgeSeatRows.Count);
        }

        /// <summary>Per live sign (snapshot order), its active own lodges by entity index, road lodges and roadless ones. A lodge listed by two
        /// signs shows once, under the first. Seats before the lunch job has seen the lodge: the catalog's (LodgeDef.Seats, the value
        /// ResortParkRulesSystem writes to the prefab), the rest -1.</summary>
        private void RefreshLodgeSeats()
        {
            m_LodgeSeatFrames++;
            // r9: paused, the people inside are the info panel's own count (a revision bump when they moved). A moved paused read rebuilds
            // the rows now, not after the 60-frame limit: the fold equals the panel in the next UI frame of the pause.
            bool read = m_Lunch.FreshenWhilePaused(out bool fresh);
            int attract = m_Attractiveness.Generation, numbers = m_Numbers.Revision, lunch = m_Lunch.SeatRevision;
            bool sinceLoad = m_Lunch.SeatsSinceLoad;
            SkiRiderSystem riders = RiderSystem;   // T351b: the lunch switch, the links and the lunches today (null: no lunch facts)
            bool lunchOn = riders != null && riders.LunchSwitchOn;
            int view = riders != null ? riders.LunchViewRevision : 0;
            bool built = m_LodgeSeatSigAttract != int.MinValue;
            if (built && attract == m_LodgeSeatSigAttract && numbers == m_LodgeSeatSigNumbers && lunch == m_LodgeSeatSigLunch &&
                sinceLoad == m_LodgeSeatSigSinceLoad && view == m_LodgeSeatSigView && lunchOn == m_LodgeSeatSigLunchOn)
            {
                if (read)
                    m_Lunch.NoteShown();   // r9: a paused read that moved nothing: the rows show the numbers just read
                return;
            }
            if (built && !fresh && m_LodgeSeatFrames < SkiDayRefreshFrames)
                return;
            m_LodgeSeatFrames = 0;
            m_Lunch.NoteShown();   // r9: DevRead's shownAgeFrames counts from the numbers this rebuild copies
            m_LodgeSeatSigAttract = attract;
            m_LodgeSeatSigNumbers = numbers;
            m_LodgeSeatSigLunch = lunch;
            m_LodgeSeatSigSinceLoad = sinceLoad;
            m_LodgeSeatSigView = view;
            m_LodgeSeatSigLunchOn = lunchOn;
            List<LodgeSeatRowData> rows = m_LodgeSeatScratch;
            rows.Clear();
            m_LodgeSeatSeen.Clear();
            m_Attractiveness.CopySigns(m_LodgeSeatSigns);
            for (int s = 0; s < m_LodgeSeatSigns.Count; s++)
            {
                Entity sign = m_LodgeSeatSigns[s];
                int first = rows.Count;
                m_Attractiveness.CopyActiveLodgeInfo(sign, m_LodgeSeatInfo);
                for (int l = 0; l < m_LodgeSeatInfo.Count; l++)
                {
                    SkiResortAttractivenessSystem.LodgeInfo info = m_LodgeSeatInfo[l];
                    if (info.Merged || !m_LodgeSeatSeen.Add(info.Lodge))
                        continue;   // merged buildings are not listed in v1 (their capacity is their own prefab's)
                    int i = info.LodgeIndex;
                    bool known = i >= 0 && i < SkiCatalog.Lodges.Count;
                    string raw = m_NameSystem.TryGetCustomName(info.Lodge, out string custom) ? custom : null;
                    var row = new LodgeSeatRowData
                    {
                        Sign = sign,
                        Lodge = info.Lodge,
                        Item = known ? SkiCatalog.Lodges[i].BuildItemId : "",
                        Number = m_Numbers.ShownNumberOf(info.Lodge),
                        RawName = raw,
                        Name = LodgeNumberRule.DisplayName(raw),
                        Road = SkiLodgeParkingSystem.IsRoadLodge(info),
                        Seats = known ? SkiCatalog.Lodges[i].Seats : -1,
                        Inside = -1,
                        Skiers = -1,
                        Fullest = -1,
                        FullestMin = -1,
                        SinceLoad = sinceLoad,
                        PerMonth = -1,
                        LunchOn = lunchOn,
                        LunchLink = riders != null && riders.LunchLinked(info.Lodge),
                        Lunches = riders != null ? riders.LunchesToday(info.Lodge) : 0,
                    };
                    if (m_Lunch.TryGetSeat(info.Lodge, out SkiDayLunchShareSystem.SeatStat st))
                    {
                        row.Seats = st.Seats;
                        row.Inside = st.Inside;
                        row.Skiers = st.Skiers;
                        row.Fullest = st.Fullest;
                        row.FullestMin = st.FullestMin;
                        row.PerMonth = st.PerMonth;
                    }
                    rows.Add(row);
                }
                // Stable order inside a sign, the same as lodgeParking's: by entity.
                rows.Sort(first, rows.Count - first,
                    Comparer<LodgeSeatRowData>.Create((a, b) => a.Lodge.Index != b.Lodge.Index ? a.Lodge.Index.CompareTo(b.Lodge.Index)
                                                                                              : a.Lodge.Version.CompareTo(b.Lodge.Version)));
            }
            bool same = rows.Count == m_LodgeSeatRows.Count;
            for (int r = 0; same && r < rows.Count; r++)
                same = rows[r].SameAs(m_LodgeSeatRows[r]);
            if (same)
                return;
            m_LodgeSeatScratch = m_LodgeSeatRows;   // swap: no allocation after warm-up
            m_LodgeSeatRows = rows;
            m_LodgeSeatRevision++;
        }

        /// <summary>The seat rows' rename poll (called from PollLodgeNames, one dictionary read per row).</summary>
        private void PollSeatNames()
        {
            bool changed = false;
            for (int i = 0; i < m_LodgeSeatRows.Count; i++)
            {
                LodgeSeatRowData r = m_LodgeSeatRows[i];
                string raw = m_NameSystem.TryGetCustomName(r.Lodge, out string custom) ? custom : null;
                if (ReferenceEquals(raw, r.RawName) || string.Equals(raw, r.RawName, StringComparison.Ordinal))
                    continue;
                r.RawName = raw;
                r.Name = LodgeNumberRule.DisplayName(raw);
                m_LodgeSeatRows[i] = r;
                changed = true;
            }
            if (changed)
                m_LodgeSeatRevision++;
        }

        /// <summary>`lodgeSeats` (bindings.ts LodgeSeatRow).</summary>
        private void WriteLodgeSeats(IJsonWriter writer)
        {
            try
            {
                writer.ArrayBegin((uint)m_LodgeSeatRows.Count);
                for (int i = 0; i < m_LodgeSeatRows.Count; i++)
                {
                    LodgeSeatRowData r = m_LodgeSeatRows[i];
                    writer.TypeBegin("SkiResortMod.LodgeSeatRow");
                    writer.PropertyName("sign");
                    UnityWriters.Write(writer, r.Sign);
                    writer.PropertyName("lodge");
                    UnityWriters.Write(writer, r.Lodge);
                    writer.PropertyName("item");
                    writer.Write(r.Item ?? "");
                    writer.PropertyName("number");
                    writer.Write(r.Number);
                    writer.PropertyName("name");
                    writer.Write(r.Name ?? "");
                    writer.PropertyName("road");
                    writer.Write(r.Road);
                    writer.PropertyName("seats");
                    writer.Write(r.Seats);
                    writer.PropertyName("inside");
                    writer.Write(r.Inside);
                    writer.PropertyName("skiers");
                    writer.Write(r.Skiers);
                    writer.PropertyName("fullest");
                    writer.Write(r.Fullest);
                    writer.PropertyName("fullestMin");
                    writer.Write(r.FullestMin);
                    writer.PropertyName("sinceLoad");
                    writer.Write(r.SinceLoad);
                    writer.PropertyName("perMonth");
                    writer.Write(r.PerMonth);
                    writer.PropertyName("lunchLink");
                    writer.Write(r.LunchLink);
                    writer.PropertyName("lunches");
                    writer.Write(r.Lunches);
                    writer.PropertyName("lunchOn");
                    writer.Write(r.LunchOn);
                    writer.TypeEnd();
                }
                writer.ArrayEnd();
            }
            catch (Exception e)
            {
                WriterFailed(writer, "lodgeSeats", e);
            }
        }
    }
}
