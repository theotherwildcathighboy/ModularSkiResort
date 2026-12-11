// SkiRiderSystem.DeckSeats (r102, docs/research/1.1/deck-lunch/RESEARCH.md option 1): visible lunch on the lodge's own seats.
// A luncher on the hidden kind-7 lunch seat (SkiRiderSystem.Lunch.cs) sits visibly on a free vanilla seat of its lodge from the end of its
// walk in (ArriveAt) to its LunchEnd. The pure picker is SkiLunchRules.PickDeckSeat / DeckHolds / SitPoseOf (LiftBatch LU-17).
//   cache    per lunch lodge, the BenchSitting ActivityLocationElements of its sub-object props (TableSetCommercial, GardenBench,
//            ChairCommercial, DeckChair: the engine registers them as seats) as world poses: prop Transform x element pose, the pose vanilla
//            seats a walker at (CreatureUtils.CalculateTransformPosition, 1.7.0f1 :342-393). Built with the lunch link rebuild
//            (RefreshLunchLinks, main thread, never per frame). Each seat keeps its prop's Transform: vanilla keeps the sub-object entities
//            when their owner is updated (SubObjectSystem.cs:2643, 3478-3523), so a rotated or nudged lodge keeps live props at new poses.
//            The lodge's Transform is compared when a seat is asked or checked, the seat's prop Transform when it is taken or checked: a
//            change caches the lodge again, re-poses its seated lunchers (and the kind-7 anchor when the lodge moved) or stands them up.
//            One "Lunch [seats]" line per lodge and load, on change only (through LogAfterFrame: the rebuild can run in the timed pass).
//   r106     vanilla makes a lodge's sub-objects again when its snow flag flips (r105 A: Grand 20 -> 31 seat props at a spring
//            midday melt; deck chairs and outdoor sofas forbid snow): a seated check or a pick compares the lodge's direct sub-object list
//            (DeckSubChanged, at most once per DeckSigFrames per lodge) and caches the lodge again at once; a luncher whose prop was replaced
//            moves to the successor prop's nearest open seat (SkiLunchRules.ReseatPick), else stands up hidden.
//   sit      at ArriveAt (LunchPass, its visibility budget): one Relative Set (the seat pose in the kind-7 anchor's frame) + the
//            RidePassengerAnimation activity, the rider's own Transform and InterpolatedTransform written to the composed pose (harmless:
//            RelativeObjectSystem.cs:167-170 draws the anchor's InterpolatedTransform x Relative, so they keep reads honest), the anchor's
//            InterpolatedTransform set to its Transform (a loaded anchor has none: IEmptySerializable), then Show. Culling and LOD of a
//            passenger use the anchor's bounds, copied every frame (PreCullingSystem.cs:1357-1363): measured to the lodge center, so a far
//            seat can pop in or out by its offset from it. The activity is BenchSitting when every character style of the creature has it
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
//            inside as before r102. Show and Hide take one unit of the line pass's visibility budget each; a stand-up hide is never
//            refused (with the budget out it is forced and counted), so no luncher stays visible on a freed seat.
// Memory only: a load adopts a seated luncher with its lunch over; AdoptLunch hides it at once (its saved pose has no Unspawned). The
// "asked inside the window" set is memory only too: after a reload past 13:45 the takers not lunched read "arrived after lunch".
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
        private const float DeckSameM = 0.05f;                     // a Transform this close (and DeckSameDot in rotation) did not move
        private const float DeckSameDot = 0.99999f;
        private const float DeckBusyM = 0.5f;                      // vanilla's seat test distance (CreatureUtils.ActivityLocationIterator)

        /// <summary>One deck seat: a BenchSitting element of a seat prop as a world pose, the prop's Transform it was cached from, and who
        /// sits on it (memory only).</summary>
        private struct DeckSeat
        {
            public Entity Prop;
            public int Element, Group;
            public float3 Pos;
            public quaternion Rot;
            public float3 PropPos;
            public quaternion PropRot;
            public bool Reachable, Busy;   // Busy: a vanilla visitor on it (the lodge's BusyAt read)
            public Entity TakenBy;         // checked lazily (DeckSeatValid)
            public int HeldFor;            // a party id, -1 = none
            public uint HeldUntil;
        }

        /// <summary>One lodge's deck seats (memory only).</summary>
        private sealed class DeckLodge
        {
            public Entity Lodge;
            public float3 At;          // the lodge's Transform when cached
            public quaternion AtRot;
            public int Props, Reachable;
            public int Rev = int.MinValue;   // the lunch lodge list revision it was cached at
            public bool Truncated;     // the sub-object walk stopped at DeckWalkMax
            public string Name;
            public readonly List<DeckSeat> Seats = new List<DeckSeat>();
            public uint BusyAt;
            public bool BusyRead;
            public uint SubSig;        // r106: the lodge's direct sub-object list when cached (DeckSubSig)
            public uint SigAt;         // r106: the frame the list was last compared (DeckSubChanged; 0: never)
        }

        private readonly Dictionary<Entity, DeckLodge> m_DeckLodges = new Dictionary<Entity, DeckLodge>();
        private readonly HashSet<Entity> m_DeckKeep = new HashSet<Entity>();
        private readonly List<Entity> m_DeckDrop = new List<Entity>();
        private readonly List<LunchDeckSeatIn> m_DeckIn = new List<LunchDeckSeatIn>();
        private readonly List<int> m_DeckHolds = new List<int>();
        private readonly List<DeckSeat> m_DeckOld = new List<DeckSeat>();
        private readonly List<Rider> m_DeckMoved = new List<Rider>();
        private readonly List<Entity> m_DeckProps = new List<Entity>();
        private readonly HashSet<Entity> m_DeckSeen = new HashSet<Entity>();
        // r102 counters (item 2): the taker keys asked inside the window today, and the takers that came after it (not "missed")
        private readonly HashSet<int> m_LunchAskedIn = new HashSet<int>();
        private readonly HashSet<int> m_LunchAfter = new HashSet<int>();
        // r102 deck counters, this load
        private int m_DeckAsked, m_DeckSat, m_DeckBench, m_DeckJoyRide, m_DeckFull, m_DeckNoSeats, m_DeckNoPose, m_DeckTogether, m_DeckApart,
            m_DeckStood, m_DeckLostSeat, m_DeckBusySeen, m_DeckTreeReads, m_DeckBuilds, m_DeckStale, m_DeckReposed, m_DeckAnchorMoves,
            m_DeckForcedHides;
        private int m_DeckSubChanges, m_DeckReseated;   // r106: rebuilds after vanilla re-created the sub-objects; lunchers moved to a successor seat
        private readonly List<LunchReseatIn> m_ReseatIn = new List<LunchReseatIn>();
        private readonly List<int> m_DeckLost = new List<int>();   // r106: indices into m_DeckOld of seated lunchers whose seat went
        private double m_DeckTreeMs;
        private bool m_DeckFirstDone;

        private void ForgetDeck()
        {
            m_DeckLodges.Clear();
            m_LunchAskedIn.Clear();
            m_LunchAfter.Clear();
            m_DeckAsked = m_DeckSat = m_DeckBench = m_DeckJoyRide = m_DeckFull = m_DeckNoSeats = m_DeckNoPose = m_DeckTogether = m_DeckApart = 0;
            m_DeckStood = m_DeckLostSeat = m_DeckBusySeen = m_DeckTreeReads = m_DeckBuilds = 0;
            m_DeckStale = m_DeckReposed = m_DeckAnchorMoves = m_DeckForcedHides = 0;
            m_DeckSubChanges = m_DeckReseated = 0;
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

        private static bool DeckSame(float3 pos, quaternion rot, float3 cachedPos, quaternion cachedRot) =>
            math.distance(pos, cachedPos) <= DeckSameM && math.abs(math.dot(rot.value, cachedRot.value)) >= DeckSameDot;

        /// <summary>With the lunch link rebuild: the deck seats of every eligible lunch lodge (and of the lodges that hold a lunch seat),
        /// cached again when new, moved or turned, or when the lodge list changed; lodges no longer listed drop their cache when nobody
        /// sits there. Main thread.</summary>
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
                else if (d.Rev == rev && DeckLodgeSame(d) && !DeckSubChanged(d, false))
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

        /// <summary>The lodge stands where its seats were cached (position and rotation).</summary>
        private bool DeckLodgeSame(DeckLodge d) =>
            EntityManager.TryGetComponent(d.Lodge, out Transform lt) && DeckSame(lt.m_Position, lt.m_Rotation, d.At, d.AtRot);

        /// <summary>Seat <paramref name="i"/>'s prop stands where the seat was cached.</summary>
        private bool DeckSeatSame(DeckLodge d, int i)
        {
            DeckSeat s = d.Seats[i];
            return Live(s.Prop) && EntityManager.TryGetComponent(s.Prop, out Transform pt) && DeckSame(pt.m_Position, pt.m_Rotation, s.PropPos, s.PropRot);
        }

        /// <summary>The lodge's deck cache: built on first use and again when the lodge moved or turned. Null for a gone lodge.</summary>
        private DeckLodge DeckOf(Entity lodge)
        {
            if (!Live(lodge) || !EntityManager.HasComponent<Transform>(lodge))
                return null;
            if (!m_DeckLodges.TryGetValue(lodge, out DeckLodge d))
            {
                m_DeckLodges[lodge] = d = new DeckLodge { Lodge = lodge };
                BuildDeckLodge(d);
            }
            else if (!DeckLodgeSame(d))
            {
                m_DeckStale++;
                BuildDeckLodge(d);
            }
            else if (DeckSubChanged(d, false))
            {
                m_DeckSubChanges++;   // r106: vanilla made the lodge's sub-objects again: the seats at once
                BuildDeckLodge(d);
            }
            return d;
        }

        /// <summary>r106: frames between two reads of a lodge's sub-object list (DeckSubChanged): a seated check or a pick sees a change
        /// within about 0.35 game minutes, and a lodge's list is read at most once in that time.</summary>
        private const uint DeckSigFrames = 64;

        /// <summary>r106 (r105 A: Grand 20 -> 31 seat props at about 11:55, Hut 5 -> 7 and Summit 10 -> 16 at about 13:00, the cache kept
        /// gone props until its next rebuild): the lodge's direct sub-object list differs from the one its seats were cached from. Vanilla
        /// makes a building's sub-objects again when its snow flag flips (WetnessSystem.cs:62-95 1.7.0f1: the Surface's accumulated snow
        /// crosses 15 of 255, a SubObjectsUpdated event for an owner whose prefab's sub-object mask has Snow; SubObjectSystem.cs:3384 the
        /// Snow requirement), and the deck chairs, outdoor sofas and parasols forbid snow (WeatherObject, docs/research/art/
        /// prop-weathering.md 4.2): a spring midday melt adds deck seats, a snowfall takes them, the placeholders roll their variants again.
        /// Read at most once per DeckSigFrames unless <paramref name="force"/> (the bridge read). Main thread.</summary>
        private bool DeckSubChanged(DeckLodge d, bool force)
        {
            uint now = m_Simulation.frameIndex;
            if (!force && d.SigAt != 0 && unchecked(now - d.SigAt) < DeckSigFrames)
                return false;
            d.SigAt = now == 0 ? 1u : now;
            return DeckSubSig(d.Lodge) != d.SubSig;
        }

        /// <summary>r106: a hash of the lodge's direct SubObject list (its length and each entity's index and version). Main thread.</summary>
        private uint DeckSubSig(Entity lodge)
        {
            uint h = 2166136261u;
            if (!EntityManager.TryGetBuffer(lodge, true, out DynamicBuffer<ObjSubObject> subs))
                return h;
            h = (h ^ (uint)subs.Length) * 16777619u;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity e = subs[i].m_SubObject;
                h = (h ^ (uint)e.Index) * 16777619u;
                h = (h ^ (uint)e.Version) * 16777619u;
            }
            return h;
        }

        /// <summary>Walks the lodge's sub-objects (depth DeckWalkDepth, at most DeckWalkMax) for props whose prefab carries BenchSitting
        /// ActivityLocationElements: one seat per element, seats of one prop next to each other (props by entity index, elements in buffer
        /// order). The seats keep their lunchers and holds by (prop, element); a seated luncher whose seat moved is set at its new pose, one
        /// whose seat went stands up hidden (inside). When the lodge moved, its kind-7 anchor is set at the new lunch seat pose first.</summary>
        private void BuildDeckLodge(DeckLodge d)
        {
            EntityManager em = EntityManager;
            m_DeckBuilds++;
            m_DeckOld.Clear();
            m_DeckOld.AddRange(d.Seats);
            d.Seats.Clear();
            d.BusyRead = false;
            d.Props = d.Reachable = 0;
            bool lodgeMoved = false;
            if (em.TryGetComponent(d.Lodge, out Transform lt))
            {
                lodgeMoved = math.distance(lt.m_Position, d.At) > DeckSameM;
                d.At = lt.m_Position;
                d.AtRot = lt.m_Rotation;
            }
            if (d.Name == null)
                d.Name = DeckNameOf(d.Lodge);
            if (lodgeMoved)
                DeckAnchorFollow(d.Lodge);
            d.SubSig = DeckSubSig(d.Lodge);   // r106: the list these seats come from (DeckSubChanged)
            d.SigAt = m_Simulation.frameIndex == 0 ? 1u : m_Simulation.frameIndex;
            m_DeckProps.Clear();
            m_DeckSeen.Clear();
            int scanned = 0;
            CollectDeckProps(d.Lodge, 1, ref scanned);
            d.Truncated = scanned >= DeckWalkMax;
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
                    d.Seats.Add(new DeckSeat
                    {
                        Prop = prop, Element = e, Group = d.Props, Pos = w.m_Position, Rot = w.m_Rotation, PropPos = pt.m_Position,
                        PropRot = pt.m_Rotation, Reachable = reach, TakenBy = Entity.Null, HeldFor = -1,
                    });
                    if (reach)
                        d.Reachable++;
                }
                if (d.Seats.Count > before)
                    d.Props++;
            }
            // carry the lunchers and holds by (prop, element)
            m_DeckMoved.Clear();
            m_DeckLost.Clear();
            for (int o = 0; o < m_DeckOld.Count; o++)
            {
                DeckSeat old = m_DeckOld[o];
                if (old.TakenBy == Entity.Null && old.HeldFor < 0)
                    continue;
                int n = -1;
                for (int i = 0; i < d.Seats.Count; i++)
                    if (d.Seats[i].Prop == old.Prop && d.Seats[i].Element == old.Element)
                    {
                        n = i;
                        break;
                    }
                Rider r = null;
                bool seated = old.TakenBy != Entity.Null && m_Riders.TryGetValue(old.TakenBy, out r) && r.State == CustodyState.DeckSeat &&
                              r.Host == d.Lodge && r.DeckSlot == o;
                if (n < 0)
                {
                    if (seated)
                    {
                        r.DeckSlot = -1;   // its seat went: a successor seat or it stands up hidden below (after every slot is remapped)
                        m_DeckLost.Add(o);
                    }
                    continue;
                }
                DeckSeat s = d.Seats[n];
                if (seated)
                {
                    s.TakenBy = old.TakenBy;
                    r.DeckSlot = n;
                    if (lodgeMoved || !DeckSame(s.Pos, s.Rot, old.Pos, old.Rot))
                        m_DeckMoved.Add(r);
                }
                s.HeldFor = old.HeldFor;
                s.HeldUntil = old.HeldUntil;
                d.Seats[n] = s;
            }
            // r106: a luncher whose seat prop vanilla replaced moves to the successor prop's nearest open seat (SkiLunchRules.ReseatPick);
            // none: it stands up hidden, as before
            uint at = m_Simulation.frameIndex;
            foreach (int o in m_DeckLost)
            {
                DeckSeat old = m_DeckOld[o];
                Rider r = m_Riders[old.TakenBy];
                m_ReseatIn.Clear();
                for (int i = 0; i < d.Seats.Count; i++)
                {
                    DeckSeat s = d.Seats[i];
                    bool heldOther = s.HeldFor >= 0 && s.HeldFor != old.HeldFor && DeckHeld(d, i, at);
                    m_ReseatIn.Add(new LunchReseatIn(s.PropPos, s.Pos, s.TakenBy == Entity.Null && !heldOther && !s.Busy));
                }
                int pick = SkiLunchRules.ReseatPick(m_ReseatIn, old.PropPos, old.Pos);
                if (pick >= 0)
                {
                    DeckSeat s = d.Seats[pick];
                    s.TakenBy = old.TakenBy;
                    s.HeldFor = -1;
                    d.Seats[pick] = s;
                    r.DeckSlot = pick;
                    m_DeckReseated++;
                }
                else
                    m_DeckLostSeat++;
                m_DeckMoved.Add(r);
            }
            foreach (Rider r in m_DeckMoved)
            {
                if (r.DeckSlot < 0)
                {
                    m_DeckStood++;
                    DeckForceHide(r);
                }
                else if (!DeckPlace(r, d.Seats[r.DeckSlot]))
                    DeckStand(r, true);
                else
                    m_DeckReposed++;
            }
            string text = $"Lunch [seats] {d.Name} {SkiLog.Ent(d.Lodge)}: {d.Seats.Count} seats ({d.Props} props)" +
                          (d.Seats.Count == 0 ? "; its lunchers stay inside"
                           : d.Reachable > 0 ? $"; {d.Reachable} of them on props linked to a walk lane (town visitors can sit there: used last)"
                           : "; no town visitor reaches them") +
                          (d.Truncated ? $"; the sub-object walk stopped at {DeckWalkMax} objects (seats past it are not used)" : "");
            if (SkiLog.Changed("lunchseats:" + SkiLog.Ent(d.Lodge), text))
                LogAfterFrame(text);
        }

        /// <summary>The lodge moved: its kind-7 anchor goes to the new lunch seat pose (Transform and InterpolatedTransform), so the
        /// riders on it (re-posed by the caller) and their culling bounds follow the lodge.</summary>
        private void DeckAnchorFollow(Entity lodge)
        {
            if (!m_LunchSeats.TryGetValue(lodge, out Anchor a) || !Live(a.Entity) || !EntityManager.HasComponent<Transform>(a.Entity))
                return;
            Transform pose = LunchSeatPose(lodge);
            EntityManager.SetComponentData(a.Entity, pose);
            if (EntityManager.HasComponent<InterpolatedTransform>(a.Entity))
                EntityManager.SetComponentData(a.Entity, new InterpolatedTransform(pose));
            m_DeckAnchorMoves++;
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
            DeckSeat s = d.Seats[i];
            if (s.TakenBy == Entity.Null)
                return false;
            if (m_Riders.TryGetValue(s.TakenBy, out Rider r) && r.State == CustodyState.DeckSeat && r.Host == d.Lodge && r.DeckSlot == i)
                return true;
            s.TakenBy = Entity.Null;
            d.Seats[i] = s;
            return false;
        }

        private bool DeckHeld(DeckLodge d, int i, uint now)
        {
            DeckSeat s = d.Seats[i];
            return s.HeldFor >= 0 && m_Parties.ContainsKey(s.HeldFor) && !SkiLunchRules.AtOrAfter(now, s.HeldUntil);
        }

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
        /// one is checked (the lodge and its seat's prop where they were cached, else the lodge is cached again: re-posed or stood up); a
        /// seated one the budget left hidden is shown. Each Show / Hide takes one unit of the visibility budget.</summary>
        private void DeckPass(Rider r, uint now, bool arrive)
        {
            if (r.DeckSlot >= 0)
            {
                DeckLodge d = DeckOf(r.Host);   // a moved or turned lodge is cached again here (its lunchers re-posed or stood up)
                if (r.DeckSlot < 0)
                    return;
                if (d != null && r.DeckSlot < d.Seats.Count && d.Seats[r.DeckSlot].TakenBy == r.Body && !DeckSeatSame(d, r.DeckSlot))
                {
                    m_DeckStale++;
                    BuildDeckLodge(d);   // the seat's prop moved or went with the lodge standing: cached again
                    if (r.DeckSlot < 0)
                        return;
                }
                bool keep = d != null && r.DeckSlot < d.Seats.Count && d.Seats[r.DeckSlot].TakenBy == r.Body && Live(d.Seats[r.DeckSlot].Prop);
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

        /// <summary>The arrival: a free deck seat (SkiLunchRules.PickDeckSeat), the rider set there (DeckPlace) and shown. None: it stays
        /// hidden inside.</summary>
        private void TrySeatOnDeck(Rider r, uint now)
        {
            m_DeckAsked++;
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
            int pick = DeckPick(d, r, now, out bool together, out int want, out int partyId, out bool allowReach);
            if (pick >= 0 && !DeckSeatSame(d, pick))
            {
                m_DeckStale++;
                BuildDeckLodge(d);   // the picked seat's prop moved or went: cached again, picked again
                pick = d.Seats.Count > 0 ? DeckPick(d, r, now, out together, out want, out partyId, out allowReach) : -1;
                if (pick >= 0 && !DeckSeatSame(d, pick))
                    pick = -1;
            }
            if (pick < 0)
            {
                m_DeckFull++;
                return;
            }
            if (EntityManager.HasComponent<RidePassengerAnimation>(r.Body))
                EntityManager.SetComponentData(r.Body, new RidePassengerAnimation { m_Activity = (byte)pose });
            if (!DeckPlace(r, d.Seats[pick]))
                return;
            DeckSeat s = d.Seats[pick];
            s.TakenBy = r.Body;
            s.HeldFor = -1;
            d.Seats[pick] = s;
            r.DeckSlot = pick;
            if (partyId >= 0 && want > 1)
            {
                m_DeckHolds.Clear();
                SkiLunchRules.DeckHolds(m_DeckIn, pick, want, allowReach, m_DeckHolds);
                foreach (int h in m_DeckHolds)
                {
                    DeckSeat hs = d.Seats[h];
                    hs.HeldFor = partyId;
                    hs.HeldUntil = r.LunchEnd;
                    d.Seats[h] = hs;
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

        /// <summary>Sets the rider at the seat on its kind-7 anchor: one Relative Set (the seat pose in the anchor's frame), the rider's
        /// own Transform and InterpolatedTransform at the composed pose (keeps reads honest; the draw composes the anchor's
        /// InterpolatedTransform x Relative), and the anchor's InterpolatedTransform set to its Transform (a loaded anchor has none). False
        /// without a live anchor.</summary>
        private bool DeckPlace(Rider r, in DeckSeat s)
        {
            EntityManager em = EntityManager;
            if (!Live(r.Vehicle) || !em.TryGetComponent(r.Vehicle, out Transform anchor))
                return false;
            if (em.HasComponent<InterpolatedTransform>(r.Vehicle))
                em.SetComponentData(r.Vehicle, new InterpolatedTransform(anchor));
            quaternion inv = math.inverse(anchor.m_Rotation);
            var rel = new Relative { m_Position = math.mul(inv, s.Pos - anchor.m_Position), m_Rotation = math.mul(inv, s.Rot), m_BoneIndex = new int3(0, -1, -1) };
            em.SetComponentData(r.Body, rel);
            Transform world = ObjectUtils.LocalToWorld(anchor, rel.ToTransform());
            em.SetComponentData(r.Body, world);
            if (em.HasComponent<InterpolatedTransform>(r.Body))
                em.SetComponentData(r.Body, new InterpolatedTransform(world));
            return true;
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
                DeckSeat s = d.Seats[i];
                bool mine = held && partyId >= 0 && s.HeldFor == partyId;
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
                if (d.Seats[i].Busy)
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
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int i = 0; i < d.Seats.Count; i++)
            {
                DeckSeat s = d.Seats[i];
                s.Busy = false;
                d.Seats[i] = s;
                if (s.Reachable)
                {
                    lo = math.min(lo, s.Pos.xz);
                    hi = math.max(hi, s.Pos.xz);
                }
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
                        DeckSeat s = d.Seats[i];
                        if (!s.Reachable || s.Busy)
                            continue;
                        var seg = new Line3.Segment(s.Pos, s.Pos + math.forward(s.Rot));
                        if (MathUtils.Distance(seg, t.m_Position, out float _) < DeckBusyM)
                        {
                            s.Busy = true;
                            d.Seats[i] = s;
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

        /// <summary>The luncher leaves its deck seat: with <paramref name="hide"/> it is hidden first (the end of the lunch, before the
        /// ski-out or walk-back set; a lost seat), then the seat is free. A release needs no hide.</summary>
        private void DeckStand(Rider r, bool hide)
        {
            if (r.DeckSlot < 0)
                return;
            if (hide)
                DeckForceHide(r);
            if (m_DeckLodges.TryGetValue(r.Host, out DeckLodge d) && r.DeckSlot < d.Seats.Count && d.Seats[r.DeckSlot].TakenBy == r.Body)
            {
                DeckSeat s = d.Seats[r.DeckSlot];
                s.TakenBy = Entity.Null;
                d.Seats[r.DeckSlot] = s;
            }
            r.DeckSlot = -1;
            m_DeckStood++;
        }

        /// <summary>Hides a luncher that stands up from its deck seat: through the visibility budget (Hide), forced when the budget is out
        /// (one hide; counted), so no luncher stays visible on a freed seat.</summary>
        private void DeckForceHide(Rider r)
        {
            EntityManager em = EntityManager;
            if (!Live(r.Body) || em.HasComponent<Unspawned>(r.Body))
                return;
            Hide(r);
            if (em.HasComponent<Unspawned>(r.Body) || (m_DevDayOff & DayOffHideShow) != 0)
                return;
            em.AddComponent<Unspawned>(r.Body);
            em.AddComponent<BatchesUpdated>(r.Body);
            m_DeckForcedHides++;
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
            r.DeckSlot >= 0 && m_DeckLodges.TryGetValue(r.Host, out DeckLodge d) && r.DeckSlot < d.Seats.Count && d.Seats[r.DeckSlot].TakenBy == r.Body;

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

        /// <summary>r106: the seats a town visitor held at each lodge's last seat check (DeckBusyRead; a lodge's flags clear at its next
        /// rebuild), summed over the lodges.</summary>
        private int DeckBusyNow()
        {
            int n = 0;
            foreach (DeckLodge d in m_DeckLodges.Values)
                for (int i = 0; i < d.Seats.Count; i++)
                    if (d.Seats[i].Busy)
                        n++;
            return n;
        }

        /// <summary>The deck part of the hourly lunch phrase. r106 (r105: "seats held by town visitors" climbed to 236 of 268 seats): that
        /// count summed every seat check of the load; now the seats held at the lodges' last checks, and the load's finds named as such.</summary>
        private string DeckText()
        {
            DeckCounts(out int seated, out int inside, out int walking);
            return $"{seated} seated on decks / {inside} inside ({walking} walking in; this load {m_DeckSat} sat down: {m_DeckBench} bench pose, " +
                   $"{m_DeckJoyRide} chair pose; {m_DeckFull} found the deck full, {m_DeckNoSeats} at a lodge with no seats, {m_DeckNoPose} with no " +
                   $"sitting clip; families {m_DeckTogether} at one table, {m_DeckApart} apart; {DeckBusyNow()} seats held by town visitors at the " +
                   $"last seat checks ({m_DeckBusySeen} seat finds this load); {m_DeckSubChanges} deck rebuilds after vanilla made a lodge's " +
                   $"props again, {m_DeckReseated} lunchers moved to a new prop's seat, {m_DeckLostSeat} stood up for a lost seat)";
        }

        private string DeckJson()
        {
            DeckCounts(out int seated, out int inside, out int walking);
            return $"\"deckSeated\":{seated},\"deckInside\":{inside},\"deckWalking\":{walking},\"deckSat\":{m_DeckSat},\"deckBench\":{m_DeckBench}," +
                   $"\"deckJoyRide\":{m_DeckJoyRide},\"deckFull\":{m_DeckFull},\"deckNoSeats\":{m_DeckNoSeats},\"deckNoPose\":{m_DeckNoPose}," +
                   $"\"deckTogether\":{m_DeckTogether},\"deckApart\":{m_DeckApart},\"deckStood\":{m_DeckStood},\"deckLostSeat\":{m_DeckLostSeat}," +
                   $"\"deckBusySeen\":{m_DeckBusySeen},\"deckTreeReads\":{m_DeckTreeReads},\"deckTreeMs\":{Ms4(m_DeckTreeMs)},\"deckBuilds\":{m_DeckBuilds}," +
                   $"\"deckStale\":{m_DeckStale},\"deckReposed\":{m_DeckReposed},\"deckAnchorMoves\":{m_DeckAnchorMoves}," +
                   $"\"deckForcedHides\":{m_DeckForcedHides},\"deckBusyNow\":{DeckBusyNow()},\"deckSubChanges\":{m_DeckSubChanges}," +
                   $"\"deckReseated\":{m_DeckReseated},\"lunchAfter\":{m_LunchAfter.Count},";
        }

        private static string M3(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        /// <summary>Dev read (bridge rider lunchseats, r102): per lodge with deck seats or lunchers its seats, props, reachable seats, our
        /// lunchers seated now (drawn / not drawn by the renderer) / inside now / walking in, the seats held for families, and three gaps
        /// the game check reads: maxDrawnGapM (a drawn seated luncher's InterpolatedTransform, the pose RelativeObjectSystem drew, vs its
        /// seat; -1 = none drawn), anchorGapM / anchorBoundsGapM (the kind-7 anchor's InterpolatedTransform and its culling bounds' center vs
        /// its Transform; -1 = no anchor), maxStaleSeatM (the live prop Transform x element vs the cached seat pose; seatsGone: props gone).
        /// Plus the deck counters. Main thread; read only apart from the link rebuild (RefreshLunchLinks).</summary>
        public string DevLunchSeats()
        {
            uint now = m_Simulation.frameIndex;
            if (m_InGame)
            {
                RefreshLunchLinks(now);
                // r106: a lodge whose sub-objects vanilla made again is cached again first (the r105 read showed seatsGone until a rebuild)
                foreach (DeckLodge dl in new List<DeckLodge>(m_DeckLodges.Values))
                    if (Live(dl.Lodge) && DeckSubChanged(dl, true))
                    {
                        m_DeckSubChanges++;
                        BuildDeckLodge(dl);
                    }
            }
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
                int seated = 0, drawn = 0, inside = 0, walking = 0, held = 0, gone = 0;
                float drawnGap = -1f, anchorGap = -1f, boundsGap = -1f, stale = d != null && d.Seats.Count > 0 ? 0f : -1f;
                foreach (Entity b in m_LunchBodies)
                {
                    if (!m_Riders.TryGetValue(b, out Rider r) || r.State != CustodyState.DeckSeat || r.Host != l)
                        continue;
                    if (DeckSitting(r))
                    {
                        seated++;
                        if (em.TryGetComponent(r.Body, out CullingInfo ci) && ci.m_CullingIndex != 0 &&
                            em.TryGetComponent(r.Body, out InterpolatedTransform it))
                        {
                            drawn++;
                            drawnGap = math.max(drawnGap, math.distance(it.m_Position, d.Seats[r.DeckSlot].Pos));
                        }
                    }
                    else if (SkiLunchRules.AtOrAfter(now, r.ArriveAt))
                        inside++;
                    else
                        walking++;
                }
                if (m_LunchSeats.TryGetValue(l, out Anchor a) && Live(a.Entity) && em.TryGetComponent(a.Entity, out Transform at))
                {
                    if (em.TryGetComponent(a.Entity, out InterpolatedTransform ait))
                        anchorGap = math.distance(ait.m_Position, at.m_Position);
                    if (em.TryGetComponent(a.Entity, out CullingInfo aci))
                        boundsGap = math.distance(MathUtils.Center(aci.m_Bounds), at.m_Position);
                }
                if (d != null)
                    for (int i = 0; i < d.Seats.Count; i++)
                    {
                        if (DeckHeld(d, i, now) && !DeckSeatValid(d, i))
                            held++;
                        DeckSeat s = d.Seats[i];
                        if (!Live(s.Prop) || !em.TryGetComponent(s.Prop, out Transform pt) || !em.TryGetComponent(s.Prop, out PrefabRef pr) ||
                            !em.TryGetBuffer(pr.m_Prefab, true, out DynamicBuffer<ActivityLocationElement> els) || s.Element >= els.Length)
                        {
                            gone++;
                            continue;
                        }
                        Transform w = ObjectUtils.LocalToWorld(pt, els[s.Element].m_Position, els[s.Element].m_Rotation);
                        stale = math.max(stale, math.distance(w.m_Position, s.Pos));
                    }
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"lodge\":\"").Append(SkiLog.Ent(l)).Append("\",\"name\":\"").Append(d != null ? d.Name : DeckNameOf(l))
                  .Append("\",\"seats\":").Append(d != null ? d.Seats.Count : -1).Append(",\"props\":").Append(d != null ? d.Props : -1)
                  .Append(",\"reachableSeats\":").Append(d != null ? d.Reachable : -1).Append(",\"truncated\":").Append(d != null && d.Truncated ? "true" : "false")
                  .Append(",\"seated\":").Append(seated).Append(",\"drawn\":").Append(drawn).Append(",\"notDrawn\":").Append(seated - drawn)
                  .Append(",\"inside\":").Append(inside).Append(",\"walkingIn\":").Append(walking).Append(",\"held\":").Append(held)
                  .Append(",\"lunchesToday\":").Append(LunchesToday(l))
                  .Append(",\"maxDrawnGapM\":").Append(M3(drawnGap)).Append(",\"anchorGapM\":").Append(M3(anchorGap))
                  .Append(",\"anchorBoundsGapM\":").Append(M3(boundsGap)).Append(",\"maxStaleSeatM\":").Append(M3(stale))
                  .Append(",\"seatsGone\":").Append(gone).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
