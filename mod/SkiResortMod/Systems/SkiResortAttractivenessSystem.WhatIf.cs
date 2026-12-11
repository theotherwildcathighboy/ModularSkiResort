// B5b (DECISIONS 397): the "if fixed" number of the hub's LiftNoPower row: the area's attraction with that lift's base station powered.
// It re-runs the last recompute's own inputs, nothing new: the served rule (LiftServedRule.AssignLinked over the same run tops, run links
// and chords), the area's run list with the new Served flags, its lift list with those lifts powered, its lodges with the summit service
// the powered tops add, and SkiResortScore.Compute with the same settings and the same smoothed efficiency (HubRules.AttractionIfLiftPowered).
// No simulation, no saved data, no ECS write.
// The served rule runs on the newly powered lifts ALONE, and a run is served when it is served now OR that pass serves it. The served set
// is a union over the directly served runs: every run AssignLinked serves is reached by a chain from ONE directly served run, and a chain's
// caps depend on that chain only (caps take the max over chains, a chain's own cap only falls). So the union equals a full re-run with
// every lift (ResortBatch HG-4b checks it), and the pass costs a few lifts' chords instead of all of them.
// Cost: that pass and one Compute per unpowered lift, at most once per recompute (the cache below is dropped when a recompute starts).
// SkiResortStatsSystem asks only for rows that show LiftNoPower, so a city with every lift powered pays a boolean test. Main thread only
// (static scratch in SkiResortScore, the run links' work lists).

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem
    {
        private bool m_WhatIfReady;                 // the served-rule inputs describe m_Cur (set at the end of Recompute)
        private bool m_WhatIfCensusArmed;           // the last recompute ran the served rule (else every run counted served)
        private SkiResortScore.ScoreSettings m_WhatIfSettings;
        private int m_WhatIfRecompute = -1;         // m_Recomputes the cache belongs to
        private readonly Dictionary<LiftKey, int> m_WhatIfPowered = new Dictionary<LiftKey, int>();
        private readonly List<LiftServedRule.Lift> m_WhatIfLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<LiftServedRule.Lift> m_WhatIfAreaLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<int> m_WhatIfServing = new List<int>(32), m_WhatIfCount = new List<int>(8);
        private readonly List<int> m_WhatIfRoot = new List<int>(32), m_WhatIfVia = new List<int>(32);
        private readonly List<float> m_WhatIfDistance = new List<float>(32);
        private readonly List<bool> m_WhatIfServed = new List<bool>(16), m_WhatIfPowerLift = new List<bool>(8);
        private readonly List<SkiResortScore.RunInput> m_WhatIfRuns = new List<SkiResortScore.RunInput>(16);
        private readonly List<SkiResortScore.LiftInput> m_WhatIfSlotLifts = new List<SkiResortScore.LiftInput>(8);
        private readonly List<SkiResortScore.LodgeInput> m_WhatIfLodges = new List<SkiResortScore.LodgeInput>(4);
        private int m_WhatIfComputes;               // this load (DUMP)
        private double m_WhatIfSumMs, m_WhatIfMaxMs;

        /// <summary>B5b: the attraction of <paramref name="sign"/>'s area if census lift (<paramref name="id"/>, <paramref name="top"/>) had
        /// power at its base station (every lift sharing that base station too). False (attraction −1) when the last recompute cannot say:
        /// no snapshot, a census that was not armed, a lift with no score view in this area, or a lift that has power. Cached per recompute.
        /// </summary>
        internal bool TryAttractionIfPowered(Entity sign, Entity id, Entity top, out int attraction)
        {
            attraction = -1;
            if (!m_WhatIfReady || !m_WhatIfCensusArmed)
                return false;
            if (m_WhatIfRecompute != m_Recomputes)
            {
                m_WhatIfPowered.Clear();
                m_WhatIfRecompute = m_Recomputes;
            }
            var key = new LiftKey(id, top);
            if (!m_WhatIfPowered.TryGetValue(key, out attraction))
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                attraction = ComputeIfPowered(sign, key);
                double ms = SkiFrameCost.Ms(t0);
                m_WhatIfComputes++;
                m_WhatIfSumMs += ms;
                if (ms > m_WhatIfMaxMs)
                    m_WhatIfMaxMs = ms;
                m_WhatIfPowered[key] = attraction;
            }
            return attraction >= 0;
        }

        /// <summary>B5b what-if count and cost this load (the stats DUMP line).</summary>
        internal string WhatIfCostText() =>
            m_WhatIfComputes == 0 ? "0 what-if(s)" :
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} what-if(s), mean {1:F3} ms, max {2:F3} ms",
                m_WhatIfComputes, m_WhatIfSumMs / m_WhatIfComputes, m_WhatIfMaxMs);

        private int ComputeIfPowered(Entity sign, LiftKey key)
        {
            if (!m_Cur.TryGetSlot(sign, out AreaSlot slot) || !m_Cur.SlotOfSign.TryGetValue(sign, out int slotIndex))
                return -1;
            // The census row of the lift in this area.
            int target = -1;
            for (int q = 0; q < slot.LiftServe.Count; q++)
            {
                int k = slot.LiftServe[q];
                if (k >= 0 && k < m_ServeLifts.Count && LiftCensusSystem.Ent(m_ServeLifts[k].Id) == key.Id &&
                    LiftCensusSystem.Ent(m_ServeLifts[k].Top) == key.Top)
                {
                    target = k;
                    break;
                }
            }
            if (target < 0 || m_ServeLifts[target].Power != LiftPower.NoPower || m_RunRefs.Count != m_RunTops.Count)
                return -1;
            // Power the base station: every serve lift on it that has no power now. The served rule runs on those lifts alone (the header).
            EntityRef baseRef = m_ServeLifts[target].Base;
            m_WhatIfLifts.Clear();
            for (int k = 0; k < m_ServeLifts.Count; k++)
            {
                if (NewlyPowered(k, baseRef))
                    m_WhatIfLifts.Add(Powered(m_ServeLifts[k]));
            }
            LiftServedRule.AssignLinked(m_RunTops, m_RunLinks, m_WhatIfLifts, m_Chords, m_WhatIfServing, m_WhatIfDistance, m_WhatIfCount,
                                        m_WhatIfRoot, m_WhatIfVia, m_TrackRuns);
            // The area's runs in slot order: served now, or served by the newly powered lifts.
            m_WhatIfServed.Clear();
            for (int i = 0; i < slot.Runs.Count; i++)
                m_WhatIfServed.Add(slot.Runs[i].Served);
            for (int i = 0; i < m_RunRefs.Count && i < m_WhatIfRoot.Count; i++)
            {
                RunRef rr = m_RunRefs[i];
                if (rr.Slot == slotIndex && rr.Index >= 0 && rr.Index < m_WhatIfServed.Count && m_WhatIfRoot[i] >= 0)
                    m_WhatIfServed[rr.Index] = true;
            }
            // The area's lifts: those on the powered base station.
            m_WhatIfPowerLift.Clear();
            for (int q = 0; q < slot.Lifts.Count; q++)
            {
                int k = q < slot.LiftServe.Count ? slot.LiftServe[q] : -1;
                m_WhatIfPowerLift.Add(NewlyPowered(k, baseRef));
            }
            // Lodges: a summit lodge not served now is served when a newly powered top of the area or a newly served run reaches it
            // (BuildLodgeInputs' rule; the area's lifts powered now already gave their answer in info.SummitServed).
            m_WhatIfAreaLifts.Clear();
            for (int k = 0; k < slot.ServeLifts.Count; k++)
            {
                int idx = slot.ServeLifts[k];
                if (NewlyPowered(idx, baseRef))
                    m_WhatIfAreaLifts.Add(Powered(m_ServeLifts[idx]));
            }
            m_WhatIfLodges.Clear();
            for (int i = 0; i < slot.ActiveInfo.Count; i++)
            {
                LodgeInfo info = slot.ActiveInfo[i];
                bool served = info.SummitServed;
                if (!served && info.LodgeIndex >= 0 && info.LodgeIndex < SkiCatalog.Lodges.Count)
                {
                    LodgeDef def = SkiCatalog.Lodges[info.LodgeIndex];
                    if (def.MuSummit > def.Mu && m_LodgeXz.TryGetValue(info.Lodge, out float2 xz))
                    {
                        served = LiftServedRule.SummitServed(xz, m_WhatIfAreaLifts, SkiCatalog.Ladder.SummitServedRadiusM);
                        for (int r = 0; !served && r < m_RunRefs.Count && r < m_RunOutlines.Count; r++)
                        {
                            RunRef rr = m_RunRefs[r];
                            served = rr.Slot == slotIndex && rr.Index < m_WhatIfServed.Count && m_WhatIfServed[rr.Index] &&
                                     LiftServedRule.OutlineWithin(xz, m_RunOutlines[r], SkiCatalog.Ladder.SummitRunRadiusM);
                        }
                    }
                }
                m_WhatIfLodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = info.LodgeIndex, SummitServed = served });
            }
            var input = new SkiResortScore.AreaInput
            {
                ActiveLodges = slot.Active.Count,
                InactiveLodges = slot.Inactive.Count,
                Efficiency = slot.StaffingUsed,
                Settings = m_WhatIfSettings,
                Lodges = m_WhatIfLodges,
                SchoolActive = slot.SchoolActive,
            };
            return HubRules.AttractionIfLiftPowered(in input, slot.Runs, m_WhatIfServed, slot.Lifts, m_WhatIfPowerLift, m_WhatIfRuns,
                                                    m_WhatIfSlotLifts);
        }

        /// <summary>Serve lift <paramref name=k/> has no power now and sits on <paramref name=baseRef/> (false for a bad index).</summary>
        private bool NewlyPowered(int k, EntityRef baseRef) =>
            k >= 0 && k < m_ServeLifts.Count && m_ServeLifts[k].Base == baseRef && m_ServeLifts[k].Power == LiftPower.NoPower;

        private static LiftServedRule.Lift Powered(LiftServedRule.Lift l)
        {
            l.Power = LiftPower.Powered;
            return l;
        }
    }
}
