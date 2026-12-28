// SkiCarrierSystem, the short breaks at the side of a trail. When a skier starts a trail, PlanRest decides once whether and where it stops:
// it opens a group at a free place (SkiRestSpots), or joins one on its way; its party does the same. Close to the place it gets its slot, in
// the order in which they come there (GiveSlot). Now and then a skier falls there instead and gets up again. MoveJob does the rest from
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
            public SkiStop At;         // Any false: it has no slot yet and skis its own line
            public float Arrived;      // on MoveJob's clock; 0 = not there yet
            public float LeaveAt;      // on the same clock; below 0 = sent on, at minus this
            public int Group;          // RestGroup.Seq
            public byte Kind, Slot;
            public bool Cheers;        // its group cheers before it goes on

            public bool Stands(float s) => Kind != RestNone && Arrived > 0f && s <= At.S;

            /// <summary>It eases over, stands or eases back: its line is not its own.</summary>
            public bool Away(float s) => At.Any && s >= At.S - At.In;
        }

        /// <summary>The skiers at one place, now or soon.</summary>
        private sealed class RestGroup
        {
            public RestSpot At;
            public int Seq, Party;
            public byte Kind;
            public bool Cheers;        // when two or more of them stand there
            public bool Timed;         // the first one has its slot: until then the times are a guess
            public float Stay, FirstLeave, LeaveAt, FreeAt, LastEta;

            /// <summary>Who is there or on the way, who stands, and the slots in use: counted anew every frame, so a skier who takes a fork, is
            /// caught or is gone holds no place.</summary>
            public int Here, Standing, Slots;
            private int m_Frame = -1, m_Here, m_Standing, m_Slots;

            public void Count(int frame, in SkierRest r, float s)
            {
                if (m_Frame != frame)
                {
                    if (m_Frame >= 0)
                    {
                        Here = m_Here;
                        Standing = m_Standing;
                        Slots = m_Slots;
                    }
                    m_Frame = frame;
                    m_Here = m_Standing = m_Slots = 0;
                }
                if (r.At.Any && s > r.At.S)
                    return;   // it went on
                m_Here++;
                if (r.At.Any)
                    Used(r.Slot + 1);
                if (r.Arrived > 0f)
                    m_Standing++;
            }

            public void Used(int slots)
            {
                Slots = math.max(Slots, slots);
                m_Slots = math.max(m_Slots, slots);
            }
        }

        /// <summary>A party's answer on a trail: every member does the same.</summary>
        private struct PartyRest
        {
            public int SpineId, Seq;   // Seq 0: no stop
            public uint At;
        }

        /// <summary>Of the skiers who start a trail with a free place: this many stop and open a group, and this many join a group on their
        /// way. A party opens one this often.</summary>
        private const float RestOpenShare = 0.25f, RestJoinShare = 0.6f, RestPartyShare = 0.35f;

        /// <summary>A group stands 14 to 22 s of movement (about 5 to 7 game minutes) after its first skier came. A place rests after a group. The
        /// skiers of a group leave one after another (s). A party waits for its last member as long as the first one may stand
        /// (SkiStopRules.MaxStandS).</summary>
        private const float RestHoldS = 14f, RestHoldMoreS = 8f, RestFreeS = 30f, RestApartS = 0.7f;

        /// <summary>Who stands on a trail that closes goes on after this (s).</summary>
        private const float RestSendS = 2f;

        /// <summary>Of the groups, this many cheer before they go on. A party always does when the one who fell is up.</summary>
        private const float RestCheerShare = 0.5f;

        /// <summary>No break within 20 game minutes of the end of the ski day (frames).</summary>
        private const uint RestLastFrames = 262144u / 72u;

        /// <summary>A group this close along the trail keeps a new place empty (m).</summary>
        private const float RestNearM = 40f;

        /// <summary>A place this close to a lift station's ground is left out (m).</summary>
        private const float RestStationM = 25f;

        private readonly Dictionary<int, PartyRest> m_PartyRests = new Dictionary<int, PartyRest>();
        private readonly List<RestComer> m_RestComers = new List<RestComer>();
        private readonly List<int> m_RestRows = new List<int>();   // their rows in m_States
        private int m_RestSeq, m_RestGroups, m_RestStops, m_RestSentOn, m_RestFalls;
        private bool m_DevMoments;   // bridge: everybody who can stops

        /// <summary>Why a skier or a place was passed over, for the bridge.</summary>
        private enum RestNo { Asked, NoPlaces, ClosedOrDark, LateInDay, PartyLate, PlaceTaken, NearStation, ShortWay, TrailEnd, Things, Fork, Count }

        private readonly int[] m_RestNo = new int[(int)RestNo.Count];

        private bool No(RestNo why)
        {
            m_RestNo[(int)why]++;
            return false;
        }

        private void ForgetRest()
        {
            m_PartyRests.Clear();
            m_RestSeq = m_RestGroups = m_RestStops = m_RestSentOn = m_RestFalls = 0;
            m_DevMoments = false;
            System.Array.Clear(m_RestNo, 0, m_RestNo.Length);
        }

        /// <summary>Once per trail, when the skier starts it: does it stop on the way, and where?</summary>
        private void PlanRest(ref CarrierState c, Spine sp)
        {
            c.Rest = default;
            RestSpot[] spots = sp.Clear?.Rests;
            if (!SkiStopRules.NeedPlaces || c.Phase != PhaseSki || c.Decided != 0 || sp.Owner.Source == SourceBowl)
                return;
            No(RestNo.Asked);
            if (spots == null || spots.Length == 0 || !sp.Owner.Open || IsDark(sp))
            {
                No(spots == null || spots.Length == 0 ? RestNo.NoPlaces : RestNo.ClosedOrDark);
                return;
            }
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
                    RestGroup with = GroupOf(sp, p.Seq);
                    if (with != null)
                        JoinRest(ref c, sp, with, true);
                    return;
                }
                m_Riders.PartyMembers(party, m_PartyMembers);
                RestGroup g = m_PartyMembers.Count <= SkiStopRules.Slots && (falls || SkiStopRules.Stops && (m_DevMoments || roll.NextFloat() < RestPartyShare)) && MayRest(c) && !PartyAhead(c)
                    ? OpenRest(ref c, sp, party, kind, ref roll) : null;
                if (m_PartyRests.Count >= PartyCacheCap)
                    m_PartyRests.Clear();
                m_PartyRests[party] = new PartyRest { SpineId = sp.Id, Seq = g?.Seq ?? 0, At = now };
                return;
            }
            if (!falls && !SkiStopRules.Stops)
                return;
            bool join = !falls && (m_DevMoments || roll.NextFloat() < RestJoinShare), open = falls || m_DevMoments || roll.NextFloat() < RestOpenShare;
            if (!(join || open) || !MayRest(c))
                return;
            if (join)
                foreach (RestGroup g in sp.Groups)
                    if (g != null && JoinRest(ref c, sp, g, false))
                        return;
            if (open)
                OpenRest(ref c, sp, 0, kind, ref roll);
        }

        /// <summary>A member of the party (m_PartyMembers) already skis this trail: this one came late, and would stop alone.</summary>
        private bool PartyAhead(in CarrierState c)
        {
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState o = ref m_States.ElementAt(i);
                if (o.SpineId == c.SpineId && o.Body != c.Body && o.S > c.S && o.Phase != PhaseWalk && o.Phase != PhaseTransfer && m_PartyMembers.Contains(o.Body))
                    return !No(RestNo.PartyLate);
            }
            return false;
        }

        /// <summary>No break for a patroller at work or at the end of the ski day.</summary>
        private bool MayRest(in CarrierState c)
        {
            SkiPatrolSweepSystem patrol = SkiPatrolSweepSystem.Current;
            return (patrol == null || !patrol.IsOnPatrol(c.Body)) && DeadlineOf(c.Body, out uint deadline) &&
                   unchecked((int)(deadline - m_Simulation.frameIndex)) > (int)RestLastFrames || No(RestNo.LateInDay);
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

        private static RestGroup GroupOf(Spine sp, int seq)
        {
            if (seq != 0 && sp.Groups != null)
                foreach (RestGroup g in sp.Groups)
                    if (g != null && g.Seq == seq)
                        return g;
            return null;
        }

        /// <summary>A new group at a free place on the skier's way, from a random one on. Null: none fits.</summary>
        private RestGroup OpenRest(ref CarrierState c, Spine sp, int party, byte kind, ref Random roll)
        {
            RestSpot[] spots = sp.Clear.Rests;
            int first = roll.NextInt(spots.Length);
            for (int k = 0; k < spots.Length; k++)
            {
                int i = (first + k) % spots.Length;
                RestGroup g = sp.Groups[i];
                if (g != null && g.FreeAt > m_ClockS && !No(RestNo.PlaceTaken) || !Fits(c, sp, spots[i], kind, out float eta) || NearStation(sp, spots[i]) && !No(RestNo.NearStation))
                    continue;
                float stay = kind != RestFall ? RestHoldS + RestHoldMoreS * roll.NextFloat()
                                              : SkiStopRules.FallS(1f) + (party != 0 ? SkiStopRules.CheerS : 0f);   // its party cheers when it is up
                float leave = eta + stay;
                sp.Groups[i] = g = new RestGroup { At = spots[i], Seq = ++m_RestSeq, Party = party, Kind = kind, Stay = stay, FirstLeave = leave, LeaveAt = leave, FreeAt = leave + RestFreeS };
                g.Cheers = SkiStopRules.Cheers && (kind == RestFall || m_DevMoments || roll.NextFloat() < RestCheerShare);
                Take(ref c, g, kind);
                m_RestGroups++;
                return g;
            }
            return null;
        }

        /// <summary>The next one of a group, when the group still stands there for a while by the time it comes.</summary>
        private bool JoinRest(ref CarrierState c, Spine sp, RestGroup g, bool family)
        {
            if (g.Here >= SkiStopRules.Slots || g.FreeAt <= m_ClockS || !family && (g.Party != 0 || g.Kind != RestBreak) ||
                !Fits(c, sp, g.At, RestBreak, out float eta) || eta > LatestAt(g))
                return false;
            WaitFor(g, eta);
            Take(ref c, g, RestBreak);
            return true;
        }

        /// <summary>The latest a skier may come to this group. A party waits, but not once it is about to go.</summary>
        private float LatestAt(RestGroup g) =>
            (Waits(g) ? math.max(g.LeaveAt, g.FirstLeave - g.Stay + SkiStopRules.MaxStandS) : g.LeaveAt) - SkiStopRules.MinStandS;

        private bool Waits(RestGroup g) => g.Party != 0 && g.LeaveAt - m_ClockS > SkiStopRules.CheerStandS;

        private void WaitFor(RestGroup g, float eta)
        {
            if (Waits(g))
                g.LeaveAt = math.max(g.LeaveAt, math.min(eta + 0.5f * RestHoldS, g.FirstLeave - g.Stay + SkiStopRules.MaxStandS));
            g.FreeAt = math.max(g.FreeAt, g.LeaveAt + RestFreeS);
        }

        private void Take(ref CarrierState c, RestGroup g, byte kind)
        {
            c.Rest = new SkierRest { LeaveAt = g.LeaveAt, Group = g.Seq, Kind = kind };
            g.Here++;
        }

        /// <summary>Is there room for this skier to ease over and back, whichever slot it gets, and when does it come there, about?</summary>
        private bool Fits(in CarrierState c, Spine sp, in RestSpot r, byte kind, out float eta)
        {
            float half = HalfAt(sp, r.S), usable = SkiCarrierRules.UsableHalfWidth(half), above = SkiStopRules.SlotM * (SkiStopRules.Slots - 1);
            float from = math.max(c.S, c.Path.SStart) + above + 10f, brake = kind == RestFall ? SkiStopRules.FallBrakeMps2 : SkiStopRules.BrakeMps2;
            eta = (float)m_ClockS + SkiStopRules.EtaS(c.Line, usable, c.S, r.S);
            if (!SkiStopRules.Plan(c.Line, usable, from, r.S, r.Side * (half - SkiStopRules.EdgeM), brake, out SkiStop at))
                return No(RestNo.ShortWay);
            at.In += above + 5f;
            at.Out += 5f;
            return (r.S + at.Out < c.Path.SEnd - NearEndM || No(RestNo.TrailEnd)) && (SkiStopRules.WayFree(sp.Clear.Sections, at) || No(RestNo.Things)) &&
                   (NoForkIn(c, sp, r.S - at.In, r.S + at.Out) || No(RestNo.Fork));
        }

        /// <summary>The skier in row <paramref name="row"/> is close to its place: it gets its slot, and before it everybody of the group who
        /// comes there earlier (SkiStopRules.Give). Who comes too late for the group, or finds no slot, skis on.</summary>
        private void GiveSlot(ref CarrierState c, int row, Spine sp, RestGroup g)
        {
            m_RestComers.Clear();
            m_RestRows.Clear();
            int who = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState o = ref m_States.ElementAt(i);
                if (o.Rest.Group != g.Seq || o.Rest.Kind == RestNone || o.Rest.At.Any || o.SpineId != sp.Id || o.Slice < 0)
                    continue;
                if (i == row)
                    who = m_RestRows.Count;
                m_RestRows.Add(i);
                m_RestComers.Add(new RestComer { Line = o.Line, Path = o.Path, S = o.S, EaseM = o.EaseM, EaseSlope = o.EaseSlope, EaseS = o.EaseS, Falls = o.Rest.Kind == RestFall, Slot = -1 });
            }
            SpineSlice slice = m_Slices[c.Slice];
            var spine = new PackedSpine { Pos = m_Pos.AsArray(), Tan = m_Tan.AsArray(), Half = m_Half.AsArray(), Offset = slice.Offset, Count = slice.Count, Step = slice.Step };
            ClearSlice at = m_ClearSlices[c.Slice];
            var things = new PackedClear { Sections = m_ClearSections.AsArray(), Gaps = m_ClearGaps.AsArray(), First = at.First, Counts = at.Counts };
            float now = (float)m_ClockS, last = g.LastEta - now, latest = g.Timed ? LatestAt(g) - now : float.MaxValue;
            int slots = g.Slots;
            SkiStopRules.Give(ref spine, ref things, m_RestComers, who, g.At.S, g.At.Side, ref slots, ref last, latest);
            g.LastEta = now + last;
            g.Used(slots);
            for (int k = 0; k < m_RestRows.Count; k++)
            {
                RestComer r = m_RestComers[k];
                if (r.Slot < 0)
                    continue;
                ref CarrierState o = ref m_States.ElementAt(m_RestRows[k]);
                if (!r.At.Any)
                    o.Rest = default;
                else
                {
                    float eta = now + r.InS;
                    if (r.Falls || !g.Timed && g.Kind == RestBreak)
                    {
                        // the group's time was a guess until now
                        float late = eta + g.Stay - g.FirstLeave;
                        g.FirstLeave += late;
                        g.LeaveAt += late;
                    }
                    g.Timed = true;
                    WaitFor(g, eta);
                    o.Rest.At = r.At;
                    o.Rest.Slot = (byte)r.Slot;
                    m_RestStops++;
                    m_RestFalls += r.Falls ? 1 : 0;
                }
            }
            c = m_States[row];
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

        /// <summary>A skier with a stop, every frame: its slot, the group's time, and the way on when the trail closes or goes dark. True: it
        /// changed.</summary>
        private bool RestEvents(ref CarrierState c, int row, Spine sp)
        {
            if (c.Rest.LeaveAt < 0f)
                return false;
            if (!sp.Owner.Open || IsDark(sp))
            {
                DropRest(ref c);
                return true;
            }
            RestGroup g = GroupOf(sp, c.Rest.Group);
            if (g == null)
            {
                if (c.Rest.At.Any)
                    return false;   // the places changed: it stands as long as it planned
                c.Rest = default;
                return true;
            }
            g.Count(m_Frame, c.Rest, c.S);
            bool changed = false;
            if (!c.Rest.At.Any)
            {
                if (c.S < math.max(g.At.S - SkiStopRules.GateM, c.Path.SStart) || c.Slice < 0)
                    return false;
                GiveSlot(ref c, row, sp, g);
                if (c.Rest.Kind == RestNone)
                    return true;
                changed = true;
            }
            float leave = g.LeaveAt + c.Rest.Slot * RestApartS;
            bool cheers = g.Cheers && g.Standing > 1;
            if (leave == c.Rest.LeaveAt && (cheers == c.Rest.Cheers || leave - m_ClockS < SkiStopRules.CheerStandS))
                return changed;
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
            if (!c.Rest.Away(c.S))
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

        /// <summary>A skier whose trail got another shape, or lies under another one now: who stands or lies there gets up and goes from where it
        /// is (<paramref name="oldS"/>: its arc before). Anybody else forgets its stop.</summary>
        private void KeepRest(ref CarrierState c, Spine sp, float oldS)
        {
            SkierRest rest = c.Rest;
            c.Rest = default;
            if (rest.Kind == RestNone || !rest.At.Any || math.abs(oldS - rest.At.S) >= SkiStopRules.FallInM)
                return;
            sp.U.Sample(c.S, out float2 p, out float2 t, out float half);
            if (!SkiStopRules.Moved(ref rest.At, c.Line, c.Path, oldS, c.S, math.dot(c.LastPos.xz - p, new float2(t.y, -t.x)), half))
                return;
            c.EaseM = c.EaseSlope = 0f;
            c.Rest = rest;
            if (rest.LeaveAt >= 0f)
                DropRest(ref c);
        }

        /// <summary>The places of these runs changed. A group at a place that is still there goes on. Where only the place left, nobody new comes
        /// near until the old group is gone. Who is not on the way over yet looks at its way again.</summary>
        private void RestsMoved(HashSet<int> spines)
        {
            foreach (int id in spines)
            {
                if (!m_SpineById.TryGetValue(id, out Spine sp) || sp.Groups == null)
                    continue;
                RestGroup[] was = sp.Groups;
                RestSpot[] spots = sp.Clear?.Rests;
                sp.Groups = spots == null || spots.Length == 0 ? null : new RestGroup[spots.Length];
                if (sp.Groups == null)
                    continue;
                for (int i = 0; i < spots.Length; i++)
                    foreach (RestGroup g in was)
                    {
                        if (g == null || g.FreeAt <= m_ClockS || g.At.Side != spots[i].Side || math.abs(g.At.S - spots[i].S) > RestNearM)
                            continue;
                        if (g.At.Equals(spots[i]))
                        {
                            sp.Groups[i] = g;
                            break;
                        }
                        if (sp.Groups[i] == null || sp.Groups[i].FreeAt < g.FreeAt)
                            sp.Groups[i] = new RestGroup { At = spots[i], Seq = ++m_RestSeq, Here = SkiStopRules.Slots, FreeAt = g.FreeAt };
                    }
            }
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState c = ref m_States.ElementAt(i);
                if (c.Rest.Kind == RestNone || c.Rest.Away(c.S) || !spines.Contains(c.SpineId) || !m_SpineById.TryGetValue(c.SpineId, out Spine sp))
                    continue;
                RestGroup g = GroupOf(sp, c.Rest.Group);
                if (g == null || (c.Rest.At.Any ? !SkiStopRules.WayFree(sp.Clear.Sections, c.Rest.At) : !Fits(c, sp, g.At, c.Rest.Kind, out _)))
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
            int without = 0;
            foreach (Spine sp in m_Spines)
            {
                places += sp.Clear?.Rests.Length ?? 0;
                without += (sp.Clear?.Rests.Length ?? 0) == 0 ? 1 : 0;
            }
            var at = new StringBuilder();
            var coming = new StringBuilder();   // who has its place and is on the way over
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Rest.At.Any && c.Rest.Arrived <= 0f && m_SpineById.TryGetValue(c.SpineId, out Spine on))
                {
                    on.U.Sample(c.Rest.At.S, out float2 p, out float2 t, out float half);
                    float2 to = p + new float2(t.y, -t.x) * (math.sign(c.Rest.At.Off) * (half - c.Rest.At.Edge));
                    coming.Append(coming.Length > 0 ? "," : "").Append(System.FormattableString.Invariant(
                        $"{{\"kind\":{c.Rest.Kind},\"group\":{c.Rest.Group},\"body\":\"{c.Body.Index}:{c.Body.Version}\",\"x\":{to.x:F1},\"y\":{c.LastPos.y:F1},\"z\":{to.y:F1},\"downX\":{t.x:F2},\"downZ\":{t.y:F2},\"side\":{(int)math.sign(c.Rest.At.Off)},\"leftM\":{c.Rest.At.S - c.S:F0} }}"));
                }
                if (!c.Rest.Stands(c.S))
                    continue;
                if (stand++ < 40)
                    at.Append(at.Length > 0 ? "," : "").Append(System.FormattableString.Invariant(
                        $"{{\"kind\":{c.Rest.Kind},\"cheers\":{(c.Rest.Cheers ? 1 : 0)},\"group\":{c.Rest.Group},\"body\":\"{c.Body.Index}:{c.Body.Version}\",\"x\":{c.LastPos.x:F1},\"y\":{c.LastPos.y:F1},\"z\":{c.LastPos.z:F1},\"leaveInS\":{math.abs(c.Rest.LeaveAt) - m_ClockS:F1} }}"));
            }
            sb.Append(",\"places\":").Append(places).Append(",\"trails\":").Append(m_Spines.Count).Append(",\"trailsWithout\":").Append(without).Append(",\"groups\":").Append(m_RestGroups).Append(",\"stops\":").Append(m_RestStops)
              .Append(",\"falls\":").Append(m_RestFalls).Append(",\"sentOn\":").Append(m_RestSentOn).Append(",\"standing\":").Append(stand).Append(",\"now\":[").Append(at).Append("],\"coming\":[").Append(coming).Append("],\"passedOver\":{");
            for (int i = 0; i < m_RestNo.Length; i++)
                sb.Append(i > 0 ? "," : "").Append('"').Append((RestNo)i).Append("\":").Append(m_RestNo[i]);
            sb.Append("}}");
            return sb.ToString();
        }
    }
}
