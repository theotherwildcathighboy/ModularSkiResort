// SkiCarrierSystem, the short breaks at the side of a trail. When a skier starts a trail, PlanRest decides once whether and where it stops:
// it opens a group at a free place (SkiRestSpots), or joins one on its way. A party stops together or not at all, and leaves when its last
// member had a moment. Now and then a skier falls there instead and gets up again; its party stops beside it. MoveJob does the rest from
// CarrierState.Rest (SkiStopRules). A trail that closes or goes dark sends everybody on.
// Memory only: after a load everybody skis on. Main thread; per frame one compare per skier, and a few reads for those with a stop.
// Engine notes: EngineNotes/SkiStopRules.md

using System.Collections.Generic;
using System.Text;
using Game.Citizens;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        internal const byte RestNone = 0, RestBreak = 1, RestFall = 2;

        /// <summary>A skier's stop on the trail it skis (job-visible).</summary>
        private struct SkierRest
        {
            public SkiStop At;
            public float Arrived;      // on MoveJob's clock; 0 = not there yet
            public float LeaveAt;      // on the same clock; below 0 = sent on, at minus this
            public int Group;          // RestGroup.Seq
            public byte Kind, Spot, Slot;
            public bool Cheers;        // its group cheers before it goes on

            public bool Stands(float s) => Kind != RestNone && Arrived > 0f && s <= At.S;
        }

        /// <summary>The skiers at one place, now or soon.</summary>
        private sealed class RestGroup
        {
            public int Seq, Party, Taken;
            public byte Kind;
            public bool Cheers;        // when there are two or more of them
            public bool Here;          // its first skier came
            public float Stay, FirstLeave, LeaveAt, FreeAt, LastEta;
        }

        /// <summary>A party's answer on a trail: every member does the same.</summary>
        private struct PartyRest
        {
            public int SpineId, Spot, Seq;   // Spot -1: no stop
            public uint At;
        }

        /// <summary>Of the skiers who start a trail with a free place: this many stop and open a group, and this many join a group on their
        /// way. A party opens one this often.</summary>
        private const float RestOpenShare = 0.08f, RestJoinShare = 0.4f, RestPartyShare = 0.15f;

        /// <summary>A group stands 14 to 22 s of movement (about 5 to 7 game minutes) after its first skier came. A place rests after a group. A
        /// party waits at most this much longer for its last member. The skiers of a group leave one after another (s).</summary>
        private const float RestHoldS = 14f, RestHoldMoreS = 8f, RestFreeS = 75f, RestPartyWaitS = 30f, RestApartS = 0.7f;

        /// <summary>Who stands on a trail that closes goes on after this (s).</summary>
        private const float RestSendS = 2f;

        /// <summary>Of the groups, this many cheer before they go on. A party always does when the one who fell is up.</summary>
        private const float RestCheerShare = 0.5f;

        /// <summary>No break within a game hour of the end of the ski day (frames).</summary>
        private const uint RestLastFrames = 262144u / 24u;

        /// <summary>A place this close to a lift station's ground is left out (m).</summary>
        private const float RestStationM = 25f;

        private readonly Dictionary<int, PartyRest> m_PartyRests = new Dictionary<int, PartyRest>();
        private int m_RestSeq, m_RestGroups, m_RestStops, m_RestSentOn, m_RestFalls;
        private bool m_DevMoments;   // bridge: everybody who can stops

        private void ForgetRest()
        {
            m_PartyRests.Clear();
            m_RestSeq = m_RestGroups = m_RestStops = m_RestSentOn = m_RestFalls = 0;
            m_DevMoments = false;
        }

        /// <summary>Once per trail, when the skier starts it: does it stop on the way, and where?</summary>
        private void PlanRest(ref CarrierState c, Spine sp)
        {
            c.Rest = default;
            RestSpot[] spots = sp.Clear?.Rests;
            if (!SkiStopRules.NeedPlaces || spots == null || spots.Length == 0 || c.Phase != PhaseSki || c.Decided != 0 || sp.Owner.Source == SourceBowl ||
                !sp.Owner.Open || IsDark(sp))
                return;
            if (sp.Groups == null || sp.Groups.Length != spots.Length)
                sp.Groups = new RestGroup[spots.Length];
            uint now = m_Simulation.frameIndex;
            var roll = new Random(math.max(1u, math.hash(new uint3((uint)c.Body.Index, (uint)c.Body.Version, now))));
            // a boarder never falls: no clip has its feet as wide as the bindings but the one it rides in
            bool falls = SkiStopRules.Falls && c.Line.Board == SkiCarrierRules.BoardNone && SkiStance.Working &&
                         roll.NextFloat() < (m_DevMoments ? 0.33f : SkiStopRules.FallShare(c.Line.Tier, sp.Band));
            byte kind = falls ? RestFall : RestBreak;
            int party = m_Riders.PartyOf(c.Body);
            if (party != 0)
            {
                if (m_PartyRests.TryGetValue(party, out PartyRest p) && SkiPartyRules.CacheHit(p.SpineId == sp.Id, p.At, now))
                {
                    if (p.Spot >= 0 && p.Spot < spots.Length && sp.Groups[p.Spot]?.Seq == p.Seq)
                        JoinRest(ref c, sp, p.Spot, true);
                    return;
                }
                m_Riders.PartyMembers(party, m_PartyMembers);
                int spot = m_PartyMembers.Count <= SkiStopRules.Slots && (falls || SkiStopRules.Stops && (m_DevMoments || roll.NextFloat() < RestPartyShare)) && MayRest(c)
                    ? OpenRest(ref c, sp, party, kind, ref roll) : -1;
                if (m_PartyRests.Count >= PartyCacheCap)
                    m_PartyRests.Clear();
                m_PartyRests[party] = new PartyRest { SpineId = sp.Id, Spot = spot, Seq = spot >= 0 ? sp.Groups[spot].Seq : 0, At = now };
                return;
            }
            if (!falls && !SkiStopRules.Stops)
                return;
            bool join = !falls && (m_DevMoments || roll.NextFloat() < RestJoinShare), open = falls || m_DevMoments || roll.NextFloat() < RestOpenShare;
            if (!(join || open) || !MayRest(c))
                return;
            if (join)
                for (int i = 0; i < spots.Length; i++)
                    if (JoinRest(ref c, sp, i, false))
                        return;
            if (open)
                OpenRest(ref c, sp, 0, kind, ref roll);
        }

        /// <summary>No break for a patroller at work or at the end of the ski day.</summary>
        private bool MayRest(in CarrierState c)
        {
            SkiPatrolSweepSystem patrol = SkiPatrolSweepSystem.Current;
            return (patrol == null || !patrol.IsOnPatrol(c.Body)) && DeadlineOf(c.Body, out uint deadline) &&
                   unchecked((int)(deadline - m_Simulation.frameIndex)) > (int)RestLastFrames;
        }

        /// <summary>When the skier's day on the hill ends, if it has an end.</summary>
        private bool DeadlineOf(Entity body, out uint deadline)
        {
            if (m_Riders.OutingSkierDeadline(body, out deadline))
                return true;   // a sightseeing tourist skis to its stay (its day note), not to its Leisure
            Entity citizen = CitizenOf(body);
            bool has = citizen != Entity.Null && EntityManager.HasComponent<Leisure>(citizen);
            deadline = has ? EntityManager.GetComponentData<Leisure>(citizen).m_LastPossibleFrame : 0u;
            return has;
        }

        /// <summary>A new group at a free place on the skier's way, from a random one on. -1: none fits.</summary>
        private int OpenRest(ref CarrierState c, Spine sp, int party, byte kind, ref Random roll)
        {
            RestSpot[] spots = sp.Clear.Rests;
            int first = roll.NextInt(spots.Length);
            for (int k = 0; k < spots.Length; k++)
            {
                int i = (first + k) % spots.Length;
                RestGroup g = sp.Groups[i];
                if (g != null && g.FreeAt > m_ClockS || !Fits(c, sp, i, 0, kind, out SkiStop at, out float eta) || NearStation(sp, spots[i]))
                    continue;
                float stay = kind != RestFall ? RestHoldS + RestHoldMoreS * roll.NextFloat()
                                              : SkiStopRules.FallS(1f) + (party != 0 ? SkiStopRules.CheerS : 0f);   // its party cheers when it is up
                float leave = eta + stay;
                sp.Groups[i] = g = new RestGroup { Seq = ++m_RestSeq, Party = party, Kind = kind, Stay = stay, FirstLeave = leave, LeaveAt = leave, FreeAt = leave + RestFreeS };
                g.Cheers = SkiStopRules.Cheers && (kind == RestFall || m_DevMoments || roll.NextFloat() < RestCheerShare);
                Take(ref c, g, i, at, eta);
                m_RestGroups++;
                m_RestFalls += kind == RestFall ? 1 : 0;
                return i;
            }
            return -1;
        }

        /// <summary>The next one of a group. A stranger comes only while the group still stands for a while, and after the ones before it: the
        /// first stands lowest and nobody skis through the group.</summary>
        private bool JoinRest(ref CarrierState c, Spine sp, int spot, bool family)
        {
            RestGroup g = sp.Groups[spot];
            if (g == null || g.Taken >= SkiStopRules.Slots || g.FreeAt <= m_ClockS || !family && (g.Party != 0 || g.Kind != RestBreak) ||
                !Fits(c, sp, spot, g.Taken, RestBreak, out SkiStop at, out float eta))
                return false;
            if (family)
            {
                if (g.LeaveAt - m_ClockS > SkiStopRules.CheerStandS)   // later the others are about to go
                    g.LeaveAt = math.min(math.max(g.LeaveAt, eta + 0.5f * RestHoldS), g.FirstLeave + RestPartyWaitS);
                g.FreeAt = math.max(g.FreeAt, g.LeaveAt + RestFreeS);
            }
            else if (eta > g.LeaveAt - SkiStopRules.MinStandS || eta < g.LastEta + 1f)
                return false;
            Take(ref c, g, spot, at, eta);
            return true;
        }

        private void Take(ref CarrierState c, RestGroup g, int spot, in SkiStop at, float eta)
        {
            c.Rest = new SkierRest { At = at, LeaveAt = g.LeaveAt + g.Taken * RestApartS, Group = g.Seq, Kind = g.Taken == 0 ? g.Kind : RestBreak,
                                     Spot = (byte)spot, Slot = (byte)g.Taken };
            g.Taken++;
            g.LastEta = eta;
            m_RestStops++;
        }

        private bool Fits(in CarrierState c, Spine sp, int spot, int slot, byte kind, out SkiStop at, out float eta)
        {
            RestSpot r = sp.Clear.Rests[spot];
            float s = SkiStopRules.SlotS(r.S, slot), half = HalfAt(sp, s), usable = SkiCarrierRules.UsableHalfWidth(half);
            eta = (float)m_ClockS + SkiStopRules.EtaS(c.Line, usable, c.S, s);
            float brake = kind == RestFall ? SkiStopRules.FallBrakeMps2 : SkiStopRules.BrakeMps2;
            return SkiStopRules.Plan(c.Line, usable, math.max(c.S, c.Path.SStart) + 10f, s, r.Side * (half - SkiStopRules.EdgeM), brake, out at) &&
                   s + at.Out < c.Path.SEnd - NearEndM && SkiStopRules.WayFree(sp.Clear.Sections, at) && NoForkIn(c, sp, s - at.In, s + at.Out);
        }

        /// <summary>A skier may leave the trail at a fork: from the decision to the fork its line stays its own.</summary>
        private bool NoForkIn(in CarrierState c, Spine sp, float a, float b)
        {
            RunGraph g = m_Graph;
            if (g == null || sp.Graph < 0)
                return false;   // not known yet
            float lead = SkiCarrierRules.ForkLeadM(c.Line);
            foreach (RunExit e in g.Exits[sp.Graph])
                if (e.Kind == RunExitKind.Split && a < e.LeaveM + SkiCarrierRules.ForkMarginM && b > e.LeaveM - lead)
                    return false;
            return true;
        }

        private bool NearStation(Spine sp, in RestSpot spot)
        {
            sp.U.Sample(spot.S, out float2 p, out _, out float half);
            for (int i = 0; i < m_KeepStations.Length; i++)
                if (m_KeepStations[i].Distance(p) < half + RestStationM)
                    return true;
            return false;
        }

        /// <summary>A skier with a stop, every frame: the group's time, and the way on when the trail closes or goes dark. True: it changed.</summary>
        private bool RestEvents(ref CarrierState c, Spine sp)
        {
            if (c.Rest.LeaveAt < 0f)
                return false;
            if (!sp.Owner.Open || IsDark(sp))
            {
                DropRest(ref c);
                return true;
            }
            RestGroup g = sp.Groups != null && c.Rest.Spot < sp.Groups.Length ? sp.Groups[c.Rest.Spot] : null;
            if (g == null || g.Seq != c.Rest.Group)
                return false;   // the places changed: it stands as long as it planned
            if (!g.Here && c.Rest.Slot == 0 && c.Rest.Arrived > 0f)
            {
                // the time it came was a guess until now
                float late = c.Rest.Arrived + g.Stay - g.FirstLeave;
                g.Here = true;
                g.FirstLeave += late;
                g.LeaveAt += late;
                g.FreeAt += late;
            }
            float leave = g.LeaveAt + c.Rest.Slot * RestApartS;
            bool cheers = g.Cheers && g.Taken > 1;
            if (leave == c.Rest.LeaveAt && (cheers == c.Rest.Cheers || leave - m_ClockS < SkiStopRules.CheerStandS))
                return false;
            c.Rest.LeaveAt = leave;
            c.Rest.Cheers = cheers;
            return true;
        }

        /// <summary>No stop for this skier: forgotten when its line is still its own, else it skis on from there. Who stands there takes the
        /// ski stance first, and ends a cheer.</summary>
        private void DropRest(ref CarrierState c)
        {
            m_RestSentOn++;
            float left = c.Rest.LeaveAt - (float)m_ClockS;
            if (c.S < c.Rest.At.S - c.Rest.At.In)
                c.Rest = default;
            else if (c.Rest.Arrived <= 0f)
                c.Rest.LeaveAt = -1f;
            else if (left > (c.Rest.Cheers ? SkiStopRules.CheerS : RestSendS))
            {
                c.Rest.Cheers = false;
                c.Rest.LeaveAt = -(float)(m_ClockS + RestSendS);
            }
            else
                c.Rest.LeaveAt = -math.max(1f, c.Rest.LeaveAt);
        }

        /// <summary>The places of these runs changed: groups end, and who is not on the way to its place yet skis on.</summary>
        private void RestsMoved(HashSet<int> spines)
        {
            foreach (int id in spines)
                if (m_SpineById.TryGetValue(id, out Spine sp))
                    sp.Groups = null;
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState c = ref m_States.ElementAt(i);
                if (c.Rest.Kind != RestNone && c.S < c.Rest.At.S - c.Rest.At.In && spines.Contains(c.SpineId))
                    c.Rest = default;
            }
        }

        /// <summary>Bridge (skier, moments): <paramref name="often"/> = every skier who can stops, every third one with a fall, and every group
        /// cheers; the counts and who stands where now.</summary>
        public string DevMoments(bool? often)
        {
            m_Job.Complete();
            if (often.HasValue)
                m_DevMoments = often.Value;
            var sb = new StringBuilder();
            sb.Append("{\"ok\":true,\"often\":").Append(m_DevMoments ? "true" : "false");
            int places = 0, stand = 0;
            foreach (Spine sp in m_Spines)
                places += sp.Clear?.Rests.Length ?? 0;
            var at = new StringBuilder();
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (!c.Rest.Stands(c.S))
                    continue;
                if (stand++ < 40)
                    at.Append(at.Length > 0 ? "," : "").Append(System.FormattableString.Invariant(
                        $"{{\"kind\":{c.Rest.Kind},\"cheers\":{(c.Rest.Cheers ? 1 : 0)},\"group\":{c.Rest.Group},\"body\":\"{c.Body.Index}:{c.Body.Version}\",\"x\":{c.LastPos.x:F1},\"y\":{c.LastPos.y:F1},\"z\":{c.LastPos.z:F1},\"leaveInS\":{math.abs(c.Rest.LeaveAt) - m_ClockS:F1}}}"));
            }
            sb.Append(",\"places\":").Append(places).Append(",\"groups\":").Append(m_RestGroups).Append(",\"stops\":").Append(m_RestStops)
              .Append(",\"falls\":").Append(m_RestFalls).Append(",\"sentOn\":").Append(m_RestSentOn).Append(",\"standing\":").Append(stand).Append(",\"now\":[").Append(at).Append("]}");
            return sb.ToString();
        }
    }
}
