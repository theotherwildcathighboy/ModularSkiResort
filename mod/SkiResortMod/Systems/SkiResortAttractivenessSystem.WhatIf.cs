// The "if fixed" number of the hub's LiftNoPower rows: the area's attraction with lift base stations powered.
// - One row (TryAttractionIfPowered): that lift's base station powered (every lift on that base with it, power comes from the base).
// - Folded rows (two or more in the area, TryAttractionAllPowered): every base station of the area's no-power lifts powered at once.
// A lift with a destroyed base or top station also reads NoPower (DestroyedRules.LiftPowerOf). Power does not fix a ruin, so such
// a lift is never powered here and its own row gets no number (HubRules.PowerFixes).
// It re-runs the last recompute's own inputs, nothing new: the served rule (LiftServedRule.AssignLinked over the same run tops, run links
// and chords), the area's run list with the new Served flags, its lift list with those lifts powered, its lodges with the summit service
// the powered tops add, and SkiResortScore.Compute with the same settings and the same smoothed efficiency (HubRules.AttractionIfLiftPowered).
// No simulation, no saved data, no ECS write.
// The served rule runs on the newly powered lifts ALONE, and a run is served when it is served now OR that pass serves it. The served set
// is a union over the directly served runs: every run AssignLinked serves is reached by a chain from ONE directly served run, and a chain's
// caps depend on that chain only (caps take the max over chains, a chain's own cap only falls). So the union equals a full re-run with
// every lift (ResortBatch HG-4b and the HG-8 fuzz check it), and the pass costs a few lifts' chords instead of all of them.
// Cost: that pass and one Compute per (area, base station) or per area, at most once per recompute (the caches below are dropped when a
// recompute starts and on load). SkiResortStatsSystem asks only for what a row shows, so a city with every lift powered pays a boolean
// test. Main thread only (static scratch in SkiResortScore, the run links' work lists).

using System.Collections.Generic;
using Game.Common;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem
    {
        /// <summary>The cache key of a one-row what-if: the area and the base station it powers.</summary>
        private readonly struct WhatIfKey : System.IEquatable<WhatIfKey>
        {
            private readonly Entity m_Sign;
            private readonly EntityRef m_Base;

            public WhatIfKey(Entity sign, EntityRef baseRef)
            {
                m_Sign = sign;
                m_Base = baseRef;
            }

            public bool Equals(WhatIfKey o) => m_Sign == o.m_Sign && m_Base == o.m_Base;
            public override bool Equals(object o) => o is WhatIfKey k && Equals(k);
            public override int GetHashCode() => m_Sign.GetHashCode() * 397 ^ m_Base.GetHashCode();
        }

        private bool m_WhatIfReady;                 // the served-rule inputs describe m_Cur (set at the end of Recompute)
        private bool m_WhatIfCensusArmed;           // the last recompute ran the served rule (else every run counted served)
        private SkiResortScore.ScoreSettings m_WhatIfSettings;
        private int m_WhatIfRecompute = -1;         // m_Recomputes the caches belong to
        private readonly Dictionary<WhatIfKey, int> m_WhatIfByBase = new Dictionary<WhatIfKey, int>();
        private readonly Dictionary<Entity, int> m_WhatIfAll = new Dictionary<Entity, int>();
        private readonly List<EntityRef> m_WhatIfBases = new List<EntityRef>(4);   // the base stations the current what-if powers
        private readonly List<LiftServedRule.Lift> m_WhatIfLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<LiftServedRule.Lift> m_WhatIfAreaLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<int> m_WhatIfServing = new List<int>(32), m_WhatIfCount = new List<int>(8);
        private readonly List<int> m_WhatIfRoot = new List<int>(32), m_WhatIfVia = new List<int>(32);
        private readonly List<float> m_WhatIfDistance = new List<float>(32);
        private readonly List<bool> m_WhatIfServed = new List<bool>(16), m_WhatIfPowerLift = new List<bool>(8);
        private readonly List<bool> m_WhatIfParkLift = new List<bool>(16), m_WhatIfClosed = new List<bool>(8);   // per run; parallel to m_WhatIfLifts
        private readonly List<SkiResortScore.RunInput> m_WhatIfRuns = new List<SkiResortScore.RunInput>(16);
        private readonly List<SkiResortScore.LiftInput> m_WhatIfSlotLifts = new List<SkiResortScore.LiftInput>(8);
        private readonly List<SkiResortScore.LodgeInput> m_WhatIfLodges = new List<SkiResortScore.LodgeInput>(4);
        private int m_WhatIfComputes;               // this load (DUMP)
        private double m_WhatIfSumMs, m_WhatIfMaxMs;

        /// <summary>Every what-if field back to its load state (OnGameLoadingComplete).</summary>
        private void ResetWhatIf()
        {
            m_WhatIfReady = false;
            m_WhatIfCensusArmed = false;
            m_WhatIfRecompute = -1;
            m_WhatIfByBase.Clear();
            m_WhatIfAll.Clear();
            m_WhatIfBases.Clear();
            m_WhatIfComputes = 0;
            m_WhatIfSumMs = m_WhatIfMaxMs = 0.0;
        }

        /// <summary>One LiftNoPower row: the attraction of <paramref name="sign"/>'s area if census lift (<paramref name="id"/>,
        /// <paramref name="top"/>) had power at its base station (every lift sharing that base station too). False (attraction −1) when
        /// the last recompute cannot say: no snapshot, a census that was not armed, a lift with no score view in this area, a lift that has
        /// power, or a lift with a destroyed station (power does not fix it). Cached per (area, base station) and recompute.</summary>
        internal bool TryAttractionIfPowered(Entity sign, Entity id, Entity top, out int attraction)
        {
            attraction = -1;
            if (!WhatIfUsable() || !m_Cur.TryGetSlot(sign, out AreaSlot slot) || !m_Cur.SlotOfSign.TryGetValue(sign, out int slotIndex))
                return false;
            int target = -1;
            for (int q = 0; q < slot.LiftServe.Count; q++)
            {
                int k = slot.LiftServe[q];
                if (k >= 0 && k < m_ServeLifts.Count && LiftCensusSystem.Ent(m_ServeLifts[k].Id) == id &&
                    LiftCensusSystem.Ent(m_ServeLifts[k].Top) == top)
                {
                    target = k;
                    break;
                }
            }
            if (target < 0 || !PowerFixes(target))
                return false;
            EntityRef baseRef = m_ServeLifts[target].Base;
            var key = new WhatIfKey(sign, baseRef);
            if (!m_WhatIfByBase.TryGetValue(key, out attraction))
            {
                m_WhatIfBases.Clear();
                m_WhatIfBases.Add(baseRef);
                attraction = TimedWhatIf(slot, slotIndex);
                m_WhatIfByBase[key] = attraction;
            }
            return attraction >= 0;
        }

        /// <summary>Folded LiftNoPower rows: the attraction of <paramref name="sign"/>'s area with the base station of every lift of
        /// the area that has no power (and no destroyed station) powered at once. False (−1) as TryAttractionIfPowered, or when no such
        /// lift exists. Cached per area and recompute.</summary>
        internal bool TryAttractionAllPowered(Entity sign, out int attraction)
        {
            attraction = -1;
            if (!WhatIfUsable() || !m_Cur.TryGetSlot(sign, out AreaSlot slot) || !m_Cur.SlotOfSign.TryGetValue(sign, out int slotIndex))
                return false;
            if (!m_WhatIfAll.TryGetValue(sign, out attraction))
            {
                m_WhatIfBases.Clear();
                for (int q = 0; q < slot.LiftServe.Count; q++)
                {
                    int k = slot.LiftServe[q];
                    if (k >= 0 && k < m_ServeLifts.Count && PowerFixes(k) && !m_WhatIfBases.Contains(m_ServeLifts[k].Base))
                        m_WhatIfBases.Add(m_ServeLifts[k].Base);
                }
                attraction = m_WhatIfBases.Count == 0 ? -1 : TimedWhatIf(slot, slotIndex);
                m_WhatIfAll[sign] = attraction;
            }
            return attraction >= 0;
        }

        /// <summary>What-if count and cost this load (the stats DUMP line).</summary>
        internal string WhatIfCostText() =>
            m_WhatIfComputes == 0 ? "0 what-if(s)" :
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} what-if(s), mean {1:F3} ms, max {2:F3} ms",
                m_WhatIfComputes, m_WhatIfSumMs / m_WhatIfComputes, m_WhatIfMaxMs);

        /// <summary>The last recompute's inputs can answer; drops the caches when a recompute ran since they were filled.</summary>
        private bool WhatIfUsable()
        {
            if (!m_WhatIfReady || !m_WhatIfCensusArmed || m_RunRefs.Count != m_RunTops.Count)
                return false;
            if (m_WhatIfRecompute != m_Recomputes)
            {
                m_WhatIfByBase.Clear();
                m_WhatIfAll.Clear();
                m_WhatIfRecompute = m_Recomputes;
            }
            return true;
        }

        private int TimedWhatIf(AreaSlot slot, int slotIndex)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int attraction = ComputeWhatIf(slot, slotIndex);
            double ms = SkiFrameCost.Ms(t0);
            m_WhatIfComputes++;
            m_WhatIfSumMs += ms;
            if (ms > m_WhatIfMaxMs)
                m_WhatIfMaxMs = ms;
            return attraction;
        }

        /// <summary>The area's attraction with the lifts on m_WhatIfBases powered (NewlyPowered).</summary>
        private int ComputeWhatIf(AreaSlot slot, int slotIndex)
        {
            // The served rule on the newly powered lifts alone (the header).
            m_WhatIfLifts.Clear();
            for (int k = 0; k < m_ServeLifts.Count; k++)
            {
                if (NewlyPowered(k))
                    m_WhatIfLifts.Add(Powered(m_ServeLifts[k]));
            }
            if (m_WhatIfLifts.Count == 0)
                return -1;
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
            // The area's parks: a park lift that gets power serves its park, unless the player closed it.
            m_WhatIfParkLift.Clear();
            for (int i = 0; i < slot.Runs.Count; i++)
                m_WhatIfParkLift.Add(slot.Runs[i].ParkLift);
            m_WhatIfClosed.Clear();
            for (int k = 0; k < m_ServeLifts.Count; k++)
            {
                if (NewlyPowered(k))
                    m_WhatIfClosed.Add(k < m_ServeClosed.Count && m_ServeClosed[k]);
            }
            for (int i = 0; i < m_RunRefs.Count; i++)
            {
                RunRef rr = m_RunRefs[i];
                if (rr.Slot == slotIndex && rr.Index >= 0 && rr.Index < m_WhatIfParkLift.Count && slot.Runs[rr.Index].ParkSize > 0)
                    m_WhatIfParkLift[rr.Index] |= LiftServedRule.ParkLiftReaches(m_RunTops[i], m_WhatIfLifts, m_Chords, m_WhatIfClosed, out _);
            }
            // The area's lifts: those the what-if powers.
            m_WhatIfPowerLift.Clear();
            for (int q = 0; q < slot.Lifts.Count; q++)
                m_WhatIfPowerLift.Add(NewlyPowered(q < slot.LiftServe.Count ? slot.LiftServe[q] : -1));
            // Lodges: a summit lodge not served now is served when a newly powered top of the area or a newly served run reaches it
            // (BuildLodgeInputs' rule; the area's lifts powered now already gave their answer in info.SummitServed).
            m_WhatIfAreaLifts.Clear();
            for (int k = 0; k < slot.ServeLifts.Count; k++)
            {
                int idx = slot.ServeLifts[k];
                if (NewlyPowered(idx))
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
                        served = LiftServedRule.SummitServed(xz, m_WhatIfAreaLifts, SkiCatalog.Ladder.SummitServedRadiusM, TopsInBaseOf(info.Lodge, m_WhatIfAreaLifts));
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
                                                    m_WhatIfSlotLifts, m_WhatIfParkLift);
        }

        /// <summary>Serve lift <paramref name="k"/> sits on a base station of m_WhatIfBases and power would make it run (false for a bad
        /// index).</summary>
        private bool NewlyPowered(int k) =>
            k >= 0 && k < m_ServeLifts.Count && m_WhatIfBases.Contains(m_ServeLifts[k].Base) && PowerFixes(k);

        /// <summary>Serve lift <paramref name="k"/> has no power and no destroyed station (HubRules.PowerFixes).</summary>
        private bool PowerFixes(int k)
        {
            LiftServedRule.Lift l = m_ServeLifts[k];
            return HubRules.PowerFixes(l.Power, StationDestroyed(l.Base), StationDestroyed(l.Top));
        }

        private bool StationDestroyed(EntityRef station)
        {
            Entity e = LiftCensusSystem.Ent(station);
            return e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<Destroyed>(e);
        }

        private static LiftServedRule.Lift Powered(LiftServedRule.Lift l)
        {
            l.Power = LiftPower.Powered;
            return l;
        }
    }
}
