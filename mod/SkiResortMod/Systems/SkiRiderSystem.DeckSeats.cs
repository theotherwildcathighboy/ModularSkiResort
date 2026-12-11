// SkiRiderSystem.DeckSeats (r102, docs/research/1.1/deck-lunch/RESEARCH.md option 1): visible lunch on the lodge's own seats.
// A luncher on the hidden kind-7 lunch seat (SkiRiderSystem.Lunch.cs) sits visibly on a free vanilla seat of its lodge from the end of its
// walk in (ArriveAt) to its LunchEnd. The pure picker is SkiLunchRules.PickDeckSeat / DeckHolds / SitPoseOf (LiftBatch LU-17).
//   cache    per lunch lodge, the BenchSitting ActivityLocationElements of its sub-object props (TableSetCommercial, GardenBench,
//            ChairCommercial, DeckChair: the engine registers them as seats) as world poses: prop Transform x element pose, the pose vanilla
//            seats a walker at (CreatureUtils.CalculateTransformPosition, 1.7.0f1 :342-393). Built with the lunch link rebuild
//            (RefreshLunchLinks, main thread, never per frame), again when the lodge moved. One "Lunch [seats]" line per lodge and load,
//            on change only (through LogAfterFrame: the rebuild can run inside the timed line pass).
//   sit      at ArriveAt (LunchPass, its visibility budget): one Relative Set (the seat pose in the kind-7 anchor's frame) + the
//            RidePassengerAnimation activity, the composed Transform (and InterpolatedTransform) written so the first drawn frame is at
//            the seat (no culling pop), then Show. The activity is BenchSitting when every character style of the creature has it
//            (CharacterStyleData.m_ActivityMask, the per-style mask vanilla's CreatureData.m_SupportedActivities is the union of,
//            ObjectInitializeSystem.cs:1424-1427), else JoyRideSitting (the chair riders' pose) when every style has that, else it stays
//            inside: a passenger activity with no clip plays clips[0] (ObjectInterpolateSystem.FindAnimationClip :4713-4715), and a
//            non-Standing passenger takes AnimatedPropID.Any (GetPropID :4810-4827), so the clip needs no prop.
//   family   a family sits at one table where its seats allow: the first member holds seats for the members still walking in, the
//            next members take a held seat or a seat at the table of a seated member.
//   vanilla  seats on props linked to a walk lane can hold a town visitor. Those seats come last, and before one is used the moving
//            object search tree is read (read only, once per lodge and frame) with vanilla's own test (a moving object within 0.5 m of the
//            seat's 1 m forward segment, CreatureUtils.ActivityLocationIterator :24-52): a visitor already sitting keeps its seat.
//            Vanilla cannot see our luncher (a passenger is in no search tree), so a visitor may later sit on it: accepted (rare,
//            roadless lodges have no linked seat).
//   end      LunchEnd hides the luncher before the ski-out or walk-back set (EndLunch). A deck full, no seats or no sitting clip: hidden
//            inside as before r102. Show and Hide take one unit of the line pass's visibility budget each.
// Memory only: a load adopts a seated luncher with its lunch over; AdoptLunch hides it at once (its saved pose has no Unspawned).
// Log discipline: no line in a decision or a sit; counters for the hourly "Riders [day]" lunch phrase and the bridge (rider lunchseats).

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using ObjSpawnLocation = Game.Objects.SpawnLocation;
using ObjSubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private const int DeckWalkDepth = 3, DeckWalkMax = 256;   // the sub-object walk (SkiLodgeSpotDiag's depth and cap)
        private const float DeckMovedM = 0.5f;                     // the lodge moved this far since its seats were cached: cache again
        private const float DeckBusyM = 0.5f;                      // vanilla's seat test distance (CreatureUtils.ActivityLocationIterator)

        /// <summary>One deck seat: a BenchSitting element of a seat prop, as a world pose.</summary>
        private struct DeckSeatPose
        {
            public Entity Prop;
            public int Element, Group;
            public float3 Pos;
            public quaternion Rot;
            public bool Reachable;
        }

        /// <summary>One lodge's deck seats and who sits on them (memory only).</summary>
        private sealed class DeckLodge
        {
            public Entity Lodge;
            public float3 At;   // the lodge's position when cached
            public int Props, Reachable;
            public int Rev = int.MinValue;   // the lunch lodge list revision it was cached at
            public string Name;
            public readonly List<DeckSeatPose> Seats = new List<DeckSeatPose>();
            public readonly List<Entity> TakenBy = new List<Entity>();   // checked lazily (DeckSeatValid)
            public readonly List<int> HeldFor = new List<int>();         // a party id, -1 = none
            public readonly List<uint> HeldUntil = new List<uint>();
            public readonly List<bool> Busy = new List<bool>();          // a vanilla visitor on it (BusyAt's read)
            public uint BusyAt;
            public bool BusyRead;
        }

        private readonly Dictionary<Entity, DeckLodge> m_DeckLodges = new Dictionary<Entity, DeckLodge>();
        private readonly HashSet<Entity> m_DeckKeep = new HashSet<Entity>();
        private readonly List<Entity> m_DeckDrop = new List<Entity>();
        private readonly List<LunchDeckSeatIn> m_DeckIn = new List<LunchDeckSeatIn>();
        private readonly List<int> m_DeckHolds = new List<int>();
        private readonly List<DeckSeatPose> m_DeckOld = new List<DeckSeatPose>();
        private readonly List<Entity> m_DeckOldTaken = new List<Entity>();
        private readonly List<int> m_DeckOldHeld = new List<int>();
        private readonly List<uint> m_DeckOldUntil = new List<uint>();
        private readonly List<Entity> m_DeckProps = new List<Entity>();
        private readonly HashSet<Entity> m_DeckSeen = new HashSet<Entity>();
        // r102 counters (item 2): the taker keys asked inside the window today, and the takers that came after it (not "missed")
        private readonly HashSet<int> m_LunchAskedIn = new HashSet<int>();
        private readonly HashSet<int> m_LunchAfter = new HashSet<int>();
        // r102 deck counters, this load
        private int m_DeckAsked, m_DeckSat, m_DeckBench, m_DeckJoyRide, m_DeckFull, m_DeckNoSeats, m_DeckNoPose, m_DeckTogether, m_DeckApart,
            m_DeckStood, m_DeckLostSeat, m_DeckBusySeen, m_DeckTreeReads, m_DeckBuilds;
        private double m_DeckTreeMs;
        private bool m_DeckFirstDone;

        private void ForgetDeck()
        {
            m_DeckLodges.Clear();
            m_LunchAskedIn.Clear();
            m_LunchAfter.Clear();
            m_DeckAsked = m_DeckSat = m_DeckBench = m_DeckJoyRide = m_DeckFull = m_DeckNoSeats = m_DeckNoPose = m_DeckTogether = m_DeckApart = 0;
            m_DeckStood = m_DeckLostSeat = m_DeckBusySeen = m_DeckTreeReads = m_DeckBuilds = 0;
            m_DeckTreeMs = 0.0;
            m_DeckFirstDone = false;
        }

        /// <summary>Once per load, after the adoption (OnUpdate, outside the lunch pass's timer): the lunch links and with them the deck
        /// seats of every lunch lodge, so each lodge's "Lunch [seats]" line is written at the load, not at the first lunch decision.
        /// Never throws (an exception turns the lunch break off, LunchFail).</summary>
        private void DeckFirstBuild()
        {
            if (m_DeckFirstDone || m_AdoptPending || !LunchOn)
                return;
            m_DeckFirstDone = true;
            try
            {
                RefreshLunchLinks(m_Simulation.frameIndex);
            }
            catch (System.Exception e)
            {
                LunchFail(e);
            }
        }

        // ================================================================ the cache

        /// <summary>With the lunch link rebuild: the deck seats of every eligible lunch lodge (and of the lodges that hold a lunch seat),
        /// cached again when new, moved or the lodge list changed (seat props change only with their lodge: the periodic link rebuild for
        /// a moved sign walks no sub-objects); lodges no longer listed drop their cache when nobody sits there. Main thread.</summary>
        private void RebuildDeckSeats(List<Entity> lodges, List<bool> eligible)
        {
            m_DeckKeep.Clear();
            for (int i = 0; i < lodges.Count; i++)
                if (eligible[i] && Live(lodges[i]))
                    m_DeckKeep.Add(lodges[i]);
            foreach (Entity lodge in m_LunchSeats.Keys)
                if (Live(lodge))
                    m_DeckKeep.Add(lodge);
            int rev = m_LunchShare != null ? m_LunchShare.LunchLodgeRevision : 0;
            foreach (Entity lodge in m_DeckKeep)
            {
                if (!m_DeckLodges.TryGetValue(lodge, out DeckLodge d))
                    m_DeckLodges[lodge] = d = new DeckLodge { Lodge = lodge };
                else if (d.Rev == rev && EntityManager.TryGetComponent(lodge, out Transform lt) && math.distance(lt.m_Position, d.At) <= DeckMovedM)
                    continue;
                d.Rev = rev;
                BuildDeckLodge(d);
            }
            m_DeckDrop.Clear();
            foreach (KeyValuePair<Entity, DeckLodge> kv in m_DeckLodges)
                if (!m_DeckKeep.Contains(kv.Key) && DeckSeatedAt(kv.Value) == 0)
                    m_DeckDrop.Add(kv.Key);
            foreach (Entity lodge in m_DeckDrop)
                m_DeckLodges.Remove(lodge);
        }

        /// <summary>The lodge's deck cache; built on first use and again when the lodge moved. Null for a gone lodge.</summary>
        private DeckLodge DeckOf(Entity lodge)
        {
            if (!Live(lodge) || !EntityManager.TryGetComponent(lodge, out Transform lt))
                return null;
            if (!m_DeckLodges.TryGetValue(lodge, out DeckLodge d))
            {
                m_DeckLodges[lodge] = d = new DeckLodge { Lodge = lodge };
                BuildDeckLodge(d);
            }
            else if (math.distance(lt.m_Position, d.At) > DeckMovedM)
                BuildDeckLodge(d);
            return d;
        }

        /// <summary>Walks the lodge's sub-objects (depth DeckWalkDepth, at most DeckWalkMax) for props whose prefab carries BenchSitting
        /// ActivityLocationElements: one seat per element, seats of one prop next to each other (props by entity index, elements in buffer
        /// order). Seats that did not move keep their luncher and hold; a luncher whose seat moved or went loses it (the next check pass
        /// hides it: inside).</summary>
        private void BuildDeckLodge(DeckLodge d)
        {
            EntityManager em = EntityManager;
            m_DeckBuilds++;
            m_DeckOld.Clear();
            m_DeckOldTaken.Clear();
            m_DeckOldHeld.Clear();
            m_DeckOldUntil.Clear();
            for (int i = 0; i < d.Seats.Count; i++)
            {
                m_DeckOld.Add(d.Seats[i]);
                m_DeckOldTaken.Add(d.TakenBy[i]);
                m_DeckOldHeld.Add(d.HeldFor[i]);
                m_DeckOldUntil.Add(d.HeldUntil[i]);
            }
            d.Seats.Clear();
            d.TakenBy.Clear();
            d.HeldFor.Clear();
            d.HeldUntil.Clear();
            d.Busy.Clear();
            d.BusyRead = false;
            d.Props = d.Reachable = 0;
            d.At = em.TryGetComponent(d.Lodge, out Transform lt) ? lt.m_Position : default;
            if (d.Name == null)
                d.Name = DeckNameOf(d.Lodge);
            m_DeckProps.Clear();
            m_DeckSeen.Clear();
            int scanned = 0;
            CollectDeckProps(d.Lodge, 1, ref scanned);
            m_DeckProps.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version));
            foreach (Entity prop in m_DeckProps)
            {
                if (!em.TryGetComponent(prop, out PrefabRef pr) || !em.TryGetComponent(prop, out Transform pt) ||
                    !em.TryGetBuffer(pr.m_Prefab, true, out DynamicBuffer<ActivityLocationElement> els))
                    continue;
                bool reach = em.TryGetComponent(prop, out ObjSpawnLocation sl) && (sl.m_ConnectedLane1 != Entity.Null || sl.m_ConnectedLane2 != Entity.Null);
                int before = d.Seats.Count;
                for (int e = 0; e < els.Length; e++)
                {
                    ActivityLocationElement el = els[e];
                    if ((el.m_ActivityMask.m_Mask & SkiLunchRules.BenchSittingBit) == 0)
                        continue;
                    Transform w = ObjectUtils.LocalToWorld(pt, el.m_Position, el.m_Rotation);   // CreatureUtils.cs:359 (1.7.0f1)
                    d.Seats.Add(new DeckSeatPose { Prop = prop, Element = e, Group = d.Props, Pos = w.m_Position, Rot = w.m_Rotation, Reachable = reach });
                    d.TakenBy.Add(Entity.Null);
                    d.HeldFor.Add(-1);
                    d.HeldUntil.Add(0u);
                    d.Busy.Add(false);
                    if (reach)
                        d.Reachable++;
                }
                if (d.Seats.Count > before)
                    d.Props++;
            }
            // carry the lunchers and holds of seats that stand where they stood
            for (int o = 0; o < m_DeckOld.Count; o++)
            {
                if (m_DeckOldTaken[o] == Entity.Null && m_DeckOldHeld[o] < 0)
                    continue;
                DeckSeatPose old = m_DeckOld[o];
                int n = -1;
                for (int i = 0; i < d.Seats.Count; i++)
                    if (d.Seats[i].Prop == old.Prop && d.Seats[i].Element == old.Element && math.distance(d.Seats[i].Pos, old.Pos) < 0.1f)
                    {
                        n = i;
                        break;
                    }
                Entity body = m_DeckOldTaken[o];
                bool seated = body != Entity.Null && m_Riders.TryGetValue(body, out Rider r) && r.State == CustodyState.DeckSeat &&
                              r.Host == d.Lodge && r.DeckSlot == o;
                if (n < 0)
                {
                    if (seated)
                        m_DeckLostSeat++;   // its DeckSlot no longer names its seat: the next check pass hides it (DeckPass)
                    continue;
                }
                if (seated)
                {
                    d.TakenBy[n] = body;
                    m_Riders[body].DeckSlot = n;
                }
                d.HeldFor[n] = m_DeckOldHeld[o];
                d.HeldUntil[n] = m_DeckOldUntil[o];
            }
            string text = $"Lunch [seats] {d.Name} {SkiLog.Ent(d.Lodge)}: {d.Seats.Count} seats ({d.Props} props)" +
                          (d.Seats.Count == 0 ? "; its lunchers stay inside"
                           : d.Reachable > 0 ? $"; {d.Reachable} of them on props linked to a walk lane (town visitors can sit there: used last)"
                           : "; no town visitor reaches them");
            if (SkiLog.Changed("lunchseats:" + SkiLog.Ent(d.Lodge), text))
                LogAfterFrame(text);
        }

        private void CollectDeckProps(Entity owner, int depth, ref int scanned)
        {
            EntityManager em = EntityManager;
            if (depth > DeckWalkDepth || !em.TryGetBuffer(owner, true, out DynamicBuffer<ObjSubObject> subs))
                return;
            for (int i = 0; i < subs.Length && scanned < DeckWalkMax; i++)
            {
                Entity e = subs[i].m_SubObject;
                if (!Live(e) || !m_DeckSeen.Add(e))
                    continue;
                scanned++;
                if (em.TryGetComponent(e, out PrefabRef pr) && em.HasBuffer<ActivityLocationElement>(pr.m_Prefab))
                    m_DeckProps.Add(e);
                CollectDeckProps(e, depth + 1, ref scanned);
            }
        }

        private string DeckNameOf(Entity lodge)
        {
            try
            {
                if (EntityManager.TryGetComponent(lodge, out PrefabRef pr) && pr.m_Prefab != Entity.Null)
                    return m_Prefabs.GetPrefabName(pr.m_Prefab);
            }
            catch (System.Exception)
            {
            }
            return "lodge";
        }

        // ================================================================ the seat state

        /// <summary>Seat <paramref name="i"/> is taken by a luncher that still sits there; a stale entry is cleared.</summary>
        private bool DeckSeatValid(DeckLodge d, int i)
        {
            Entity b = d.TakenBy[i];
            if (b == Entity.Null)
                return false;
            if (m_Riders.TryGetValue(b, out Rider r) && r.State == CustodyState.DeckSeat && r.Host == d.Lodge && r.DeckSlot == i)
                return true;
            d.TakenBy[i] = Entity.Null;
            return false;
        }

        private bool DeckHeld(DeckLodge d, int i, uint now) =>
            d.HeldFor[i] >= 0 && m_Parties.ContainsKey(d.HeldFor[i]) && !SkiLunchRules.AtOrAfter(now, d.HeldUntil[i]);

        private int DeckSeatedAt(DeckLodge d)
        {
            int n = 0;
            for (int i = 0; i < d.Seats.Count; i++)
                if (DeckSeatValid(d, i))
                    n++;
            return n;
        }

        /// <summary>The lunch pass's arrival test: the walk in is over, the lunch break is on and no deck seat was asked for this lunch.</summary>
        private static bool DeckArrival(Rider r, uint now, bool on) =>
            on && !r.DeckTried && r.DeckSlot < 0 && !r.LunchAdopted && !r.LunchStuck && SkiLunchRules.AtOrAfter(now, r.ArriveAt);

        /// <summary>In the lunch pass for a luncher whose lunch is not over: an arrival asks once for a deck seat (TrySeatOnDeck); a seated
        /// one whose seat went stands up hidden (inside); a seated one the budget left hidden is shown. Each Show / Hide takes one unit of
        /// the visibility budget; with none left the next pass asks again.</summary>
        private void DeckPass(Rider r, uint now, bool arrive)
        {
            if (r.DeckSlot >= 0)
            {
                bool keep = m_DeckLodges.TryGetValue(r.Host, out DeckLodge d) && r.DeckSlot < d.Seats.Count && d.TakenBy[r.DeckSlot] == r.Body &&
                            Live(d.Seats[r.DeckSlot].Prop);
                if (!keep)
                {
                    m_DeckLostSeat++;
                    DeckStand(r, true);
                    return;
                }
                if (EntityManager.HasComponent<Unspawned>(r.Body))
                    Show(r);   // a show the budget refused when it sat down
                return;
            }
            if (!arrive)
                return;
            if (m_VisBudget <= 0)
            {
                m_LineBacklog = true;   // the seat is asked in the next pass
                return;
            }
            r.DeckTried = true;
            TrySeatOnDeck(r, now);
        }

        /// <summary>The arrival: a free deck seat (SkiLunchRules.PickDeckSeat), the rider set there (one Relative Set, the activity, the
        /// composed Transform) and shown. None: it stays hidden inside.</summary>
        private void TrySeatOnDeck(Rider r, uint now)
        {
            m_DeckAsked++;
            EntityManager em = EntityManager;
            DeckLodge d = DeckOf(r.Host);
            if (d == null || d.Seats.Count == 0)
            {
                m_DeckNoSeats++;
                return;
            }
            ActivityType pose = DeckSitActivity(r.Body);
            if (pose == ActivityType.None)
            {
                m_DeckNoPose++;
                return;
            }
            if (!Live(r.Vehicle) || !em.TryGetComponent(r.Vehicle, out Transform anchor))
                return;
            int pick = DeckPick(d, r, now, out bool together, out int want, out int partyId, out bool allowReach);
            if (pick < 0)
            {
                m_DeckFull++;
                return;
            }
            DeckSeatPose s = d.Seats[pick];
            if (!Live(s.Prop))
            {
                m_DeckLostSeat++;
                return;
            }
            quaternion inv = math.inverse(anchor.m_Rotation);
            var rel = new Relative { m_Position = math.mul(inv, s.Pos - anchor.m_Position), m_Rotation = math.mul(inv, s.Rot), m_BoneIndex = new int3(0, -1, -1) };
            em.SetComponentData(r.Body, rel);
            if (em.HasComponent<RidePassengerAnimation>(r.Body))
                em.SetComponentData(r.Body, new RidePassengerAnimation { m_Activity = (byte)pose });
            // the composed pose (SkiRiderSystem.Compose: the anchor's Transform x Relative): a culled rider's own Transform is stale
            // (spike Q1), so the first drawn frame would start where it boarded; written here, it starts at the seat
            Transform world = ObjectUtils.LocalToWorld(anchor, rel.ToTransform());
            em.SetComponentData(r.Body, world);
            if (em.HasComponent<InterpolatedTransform>(r.Body))
                em.SetComponentData(r.Body, new InterpolatedTransform(world));
            d.TakenBy[pick] = r.Body;
            d.HeldFor[pick] = -1;
            r.DeckSlot = pick;
            r.DeckPose = pose;
            if (partyId >= 0 && want > 1)
            {
                m_DeckHolds.Clear();
                SkiLunchRules.DeckHolds(m_DeckIn, pick, want, allowReach, m_DeckHolds);
                foreach (int h in m_DeckHolds)
                {
                    d.HeldFor[h] = partyId;
                    d.HeldUntil[h] = r.LunchEnd;
                }
            }
            Show(r);
            m_DeckSat++;
            if (pose == ActivityType.BenchSitting)
                m_DeckBench++;
            else
                m_DeckJoyRide++;
            if (partyId >= 0)
            {
                if (together)
                    m_DeckTogether++;
                else
                    m_DeckApart++;
            }
        }

        /// <summary>The picker's input for this rider (m_DeckIn) and its pick. The family: the members at this lodge still walking in or
        /// not yet asked (want), the table of a seated member (partyGroup), the seats held for it. Seats vanilla visitors can reach are
        /// read from the moving search tree only when the seats nobody can reach do not seat the whole family.</summary>
        private int DeckPick(DeckLodge d, Rider r, uint now, out bool together, out int want, out int partyId, out bool allowReach)
        {
            Party p = PartyOfRider(r.Body);
            partyId = p != null ? p.Id : -1;
            int partyGroup = -1;
            want = 1;
            if (p != null)
            {
                foreach (Entity m in p.Members)
                {
                    if (m == r.Body || !m_Riders.TryGetValue(m, out Rider mr) || mr.State != CustodyState.DeckSeat || mr.Host != r.Host)
                        continue;
                    if (mr.DeckSlot >= 0 && mr.DeckSlot < d.Seats.Count && DeckSeatValid(d, mr.DeckSlot))
                    {
                        if (partyGroup < 0)
                            partyGroup = d.Seats[mr.DeckSlot].Group;
                    }
                    else if (!mr.DeckTried && !mr.LunchAdopted)
                        want++;
                }
                if (m_LunchMemo.TryGetValue(p.Id, out LunchMemo memo) && memo.Lodge == r.Host)
                    want += memo.Pending.Count;
            }
            bool heldMineReach = false, groupReach = false;
            m_DeckIn.Clear();
            for (int i = 0; i < d.Seats.Count; i++)
            {
                bool held = DeckHeld(d, i, now);
                bool mine = held && partyId >= 0 && d.HeldFor[i] == partyId;
                DeckSeatPose s = d.Seats[i];
                m_DeckIn.Add(new LunchDeckSeatIn(s.Group, DeckSeatValid(d, i), held && !mine, mine, s.Reachable, false));
                heldMineReach |= mine && s.Reachable;
                groupReach |= s.Group == partyGroup && s.Reachable;
            }
            allowReach = false;
            int pick = SkiLunchRules.PickDeckSeat(m_DeckIn, partyGroup, want, false, out together);
            if (d.Reachable == 0 || (pick >= 0 && together && !heldMineReach && !groupReach))
                return pick;
            DeckBusyRead(d, now);
            for (int i = 0; i < m_DeckIn.Count; i++)
                if (d.Busy[i])
                {
                    LunchDeckSeatIn s = m_DeckIn[i];
                    s.VanillaBusy = true;
                    m_DeckIn[i] = s;
                }
            allowReach = true;
            return SkiLunchRules.PickDeckSeat(m_DeckIn, partyGroup, want, true, out together);
        }

        /// <summary>The vanilla visitors on the lodge's reachable seats, read once per lodge and frame: the moving search tree (read only)
        /// around them, then vanilla's test per seat (CreatureUtils.ActivityLocationIterator: a moving object within 0.5 m of the seat's
        /// 1 m forward segment).</summary>
        private void DeckBusyRead(DeckLodge d, uint now)
        {
            if (d.BusyRead && d.BusyAt == now)
                return;
            d.BusyRead = true;
            d.BusyAt = now;
            for (int i = 0; i < d.Busy.Count; i++)
                d.Busy[i] = false;
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int i = 0; i < d.Seats.Count; i++)
                if (d.Seats[i].Reachable)
                {
                    lo = math.min(lo, d.Seats[i].Pos.xz);
                    hi = math.max(hi, d.Seats[i].Pos.xz);
                }
            if (lo.x > hi.x)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_DeckTreeReads++;
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_Search.GetMovingSearchTree(readOnly: true, out JobHandle deps);
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            deps.Complete();
            SkiWaitProbe.TreeWaitMs += SkiWaitProbe.Ms(w0);
            SkiWaitProbe.TreeWaits++;
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new DeckBusyIterator { m_Box = new Bounds2(lo - 2f, hi + 2f), m_Found = found };
                tree.Iterate(ref it);
                EntityManager em = EntityManager;
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (m_Riders.ContainsKey(e) || !em.TryGetComponent(e, out Transform t))
                        continue;
                    for (int i = 0; i < d.Seats.Count; i++)
                    {
                        DeckSeatPose s = d.Seats[i];
                        if (!s.Reachable || d.Busy[i])
                            continue;
                        var seg = new Line3.Segment(s.Pos, s.Pos + math.forward(s.Rot));
                        if (MathUtils.Distance(seg, t.m_Position, out float _) < DeckBusyM)
                        {
                            d.Busy[i] = true;
                            m_DeckBusySeen++;
                        }
                    }
                }
            }
            finally
            {
                found.Dispose();
            }
            m_DeckTreeMs += SkiWaitProbe.Ms(t0);
        }

        /// <summary>The moving objects whose bounds touch the box (the caller tests each against the seats).</summary>
        private struct DeckBusyIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 m_Box;
            public NativeList<Entity> m_Found;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Box);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity item)
            {
                if (MathUtils.Intersect(bounds.m_Bounds.xz, m_Box))
                    m_Found.Add(item);
            }
        }

        /// <summary>The luncher leaves its deck seat: the seat is free, and with <paramref name="hide"/> the rider is hidden (the end of the
        /// lunch, before the ski-out or walk-back set; a release needs no hide).</summary>
        private void DeckStand(Rider r, bool hide)
        {
            if (r.DeckSlot < 0)
                return;
            if (m_DeckLodges.TryGetValue(r.Host, out DeckLodge d) && r.DeckSlot < d.TakenBy.Count && d.TakenBy[r.DeckSlot] == r.Body)
                d.TakenBy[r.DeckSlot] = Entity.Null;
            r.DeckSlot = -1;
            m_DeckStood++;
            if (hide && !EntityManager.HasComponent<Unspawned>(r.Body))
                Hide(r);
        }

        /// <summary>The sitting activity of this creature (SkiLunchRules.SitPoseOf over its styles' masks): every character style it draws
        /// (its MeshGroup's sub-mesh groups -> the prefab's CharacterElement -> CharacterStyleData.m_ActivityMask, as RelativeObjectSystem
        /// picks a style, :354-358), else its prefab's CreatureData.m_SupportedActivities (vanilla's own seat gate). None: it stays inside.</summary>
        private ActivityType DeckSitActivity(Entity body)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(body, out PrefabRef pr) || pr.m_Prefab == Entity.Null)
                return ActivityType.None;
            uint mask = uint.MaxValue;
            bool any = false;
            if (em.TryGetBuffer(pr.m_Prefab, true, out DynamicBuffer<CharacterElement> chars) && chars.Length > 0)
            {
                if (em.TryGetBuffer(body, true, out DynamicBuffer<MeshGroup> groups) && groups.Length > 0)
                {
                    for (int g = 0; g < groups.Length; g++)
                    {
                        int idx = groups[g].m_SubMeshGroup;
                        if (idx < chars.Length && em.TryGetComponent(chars[idx].m_Style, out CharacterStyleData sd))
                        {
                            mask &= sd.m_ActivityMask.m_Mask;
                            any = true;
                        }
                    }
                }
                else if (em.TryGetComponent(chars[0].m_Style, out CharacterStyleData sd0))
                {
                    mask &= sd0.m_ActivityMask.m_Mask;
                    any = true;
                }
            }
            if (!any && em.TryGetComponent(pr.m_Prefab, out CreatureData cd))
            {
                mask = cd.m_SupportedActivities.m_Mask;
                any = true;
            }
            if (!any)
                return ActivityType.None;
            switch (SkiLunchRules.SitPoseOf(mask))
            {
                case LunchSitPose.Bench:
                    return ActivityType.BenchSitting;
                case LunchSitPose.JoyRide:
                    return ActivityType.JoyRideSitting;
                default:
                    return ActivityType.None;
            }
        }

        // ================================================================ reads (the hourly line, the rider read, the bridge)

        /// <summary>Our lunchers now: seated on a deck, inside (the walk in over, no seat) and walking in.</summary>
        private void DeckCounts(out int seated, out int inside, out int walking)
        {
            seated = inside = walking = 0;
            uint now = m_Simulation.frameIndex;
            foreach (Entity b in m_LunchBodies)
            {
                if (!m_Riders.TryGetValue(b, out Rider r) || r.State != CustodyState.DeckSeat)
                    continue;
                if (DeckSitting(r))
                    seated++;
                else if (SkiLunchRules.AtOrAfter(now, r.ArriveAt))
                    inside++;
                else
                    walking++;
            }
        }

        private bool DeckSitting(Rider r) =>
            r.DeckSlot >= 0 && m_DeckLodges.TryGetValue(r.Host, out DeckLodge d) && r.DeckSlot < d.TakenBy.Count && d.TakenBy[r.DeckSlot] == r.Body;

        /// <summary>r102: the claimed day skiers on ski carriers (runs and boot walks; the rider table holds the rest), for the lunch
        /// window's denominator (LunchWindowTally.CustodyDaySkiers).</summary>
        private int ClaimedOnCarriers()
        {
            int n = 0;
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Day && !kv.Value.Outing && Live(kv.Key))
                    n++;
            return n;
        }

        /// <summary>The deck part of the hourly lunch phrase.</summary>
        private string DeckText()
        {
            DeckCounts(out int seated, out int inside, out int walking);
            return $"{seated} seated on decks / {inside} inside ({walking} walking in; this load {m_DeckSat} sat down: {m_DeckBench} bench pose, " +
                   $"{m_DeckJoyRide} chair pose; {m_DeckFull} found the deck full, {m_DeckNoSeats} at a lodge with no seats, {m_DeckNoPose} with no " +
                   $"sitting clip; families {m_DeckTogether} at one table, {m_DeckApart} apart; {m_DeckBusySeen} seats held by town visitors)";
        }

        private string DeckJson()
        {
            DeckCounts(out int seated, out int inside, out int walking);
            return $"\"deckSeated\":{seated},\"deckInside\":{inside},\"deckWalking\":{walking},\"deckSat\":{m_DeckSat},\"deckBench\":{m_DeckBench}," +
                   $"\"deckJoyRide\":{m_DeckJoyRide},\"deckFull\":{m_DeckFull},\"deckNoSeats\":{m_DeckNoSeats},\"deckNoPose\":{m_DeckNoPose}," +
                   $"\"deckTogether\":{m_DeckTogether},\"deckApart\":{m_DeckApart},\"deckStood\":{m_DeckStood},\"deckLostSeat\":{m_DeckLostSeat}," +
                   $"\"deckBusySeen\":{m_DeckBusySeen},\"deckTreeReads\":{m_DeckTreeReads},\"deckTreeMs\":{Ms4(m_DeckTreeMs)},\"deckBuilds\":{m_DeckBuilds}," +
                   $"\"lunchAfter\":{m_LunchAfter.Count},";
        }

        /// <summary>Dev read (bridge rider lunchseats, r102): per lodge with deck seats or lunchers its seats, props, reachable seats, our
        /// lunchers seated now / inside now / walking in, the seats held for families, and the largest gap between a seated luncher's own
        /// Transform and its seat (the composed Transform write: 0 expected). Plus the deck counters. Main thread.</summary>
        public string DevLunchSeats()
        {
            uint now = m_Simulation.frameIndex;
            if (m_InGame)
                RefreshLunchLinks(now);
            var lodges = new HashSet<Entity>(m_DeckLodges.Keys);
            foreach (Entity l in m_LunchSeats.Keys)
                lodges.Add(l);
            var sb = new StringBuilder(512);
            sb.Append("{\"frame\":").Append(now).Append(",\"lunchOn\":").Append(LunchOn ? "true" : "false").Append(',').Append(DeckJson())
              .Append("\"lodges\":[");
            bool first = true;
            EntityManager em = EntityManager;
            foreach (Entity l in lodges)
            {
                m_DeckLodges.TryGetValue(l, out DeckLodge d);
                int seated = 0, inside = 0, walking = 0, held = 0;
                float gap = 0f;
                foreach (Entity b in m_LunchBodies)
                {
                    if (!m_Riders.TryGetValue(b, out Rider r) || r.State != CustodyState.DeckSeat || r.Host != l)
                        continue;
                    if (DeckSitting(r))
                    {
                        seated++;
                        if (em.TryGetComponent(r.Body, out Transform own))
                            gap = math.max(gap, math.distance(own.m_Position, d.Seats[r.DeckSlot].Pos));
                    }
                    else if (SkiLunchRules.AtOrAfter(now, r.ArriveAt))
                        inside++;
                    else
                        walking++;
                }
                if (d != null)
                    for (int i = 0; i < d.Seats.Count; i++)
                        if (DeckHeld(d, i, now) && !DeckSeatValid(d, i))
                            held++;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"lodge\":\"").Append(SkiLog.Ent(l)).Append("\",\"name\":\"").Append(d != null ? d.Name : DeckNameOf(l))
                  .Append("\",\"seats\":").Append(d != null ? d.Seats.Count : -1).Append(",\"props\":").Append(d != null ? d.Props : -1)
                  .Append(",\"reachableSeats\":").Append(d != null ? d.Reachable : -1).Append(",\"seated\":").Append(seated)
                  .Append(",\"inside\":").Append(inside).Append(",\"walkingIn\":").Append(walking).Append(",\"held\":").Append(held)
                  .Append(",\"lunchesToday\":").Append(LunchesToday(l))
                  .Append(",\"maxSeatGapM\":").Append(gap.ToString("0.000", CultureInfo.InvariantCulture)).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
