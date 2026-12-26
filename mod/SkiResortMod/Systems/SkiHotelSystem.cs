// The hotels that belong to a ski area (HotelWalkRules): every building with a hotel company whose door is at most a 900 m walk from a road
// lodge (not one the player switched off), whoever built it and whatever its zone. The nearer walk decides between two ski areas. A hotel used
// as a lodge (SkiMergedLodge) belongs to the area it counts for, whatever its walk, as in every release before. Nothing is saved.
// One Burst job reads the hotel companies, their rooms and guests, and compares a key of the hotels, the lodges and the net with the key of the last
// search; only another key walks the net again. The main thread hands over a handful of lodges and copies the finished rows: no wait.
// The job runs only while somebody looks (Watch: the hub, a card, the tile "Use as lodge", a bridge question), at most every PollFrames frames,
// paused too. Nobody else reads it: no income, attraction or guest depends on these rows.

using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Mathematics;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One hotel of the city. Sign Null: it belongs to no ski area. WalkM below 0: no road lodge within the walk.</summary>
    internal struct SkiHotel
    {
        public Entity Building, Sign, Lodge;
        public float WalkM;
        public int Rooms, Rented, People;
        /// <summary>Of People, those at one of our lodges or on the hill now.</summary>
        public int Skiing;
    }

    public sealed partial class SkiHotelSystem : GameSystemBase
    {
        private const int PollFrames = 64;

        private struct Row
        {
            public Entity Building, Lodge;
            public float WalkM;
            public int Rooms, Rented, People, Skiing;
        }

        private struct Door
        {
            public Entity Edge;
            public float At, Access;
        }

        private struct Walk
        {
            public Entity Lodge;
            public float Meters;
        }

        private SkiPrefabCatalogSystem m_Catalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiRiderSystem m_Riders;
        private OffSeasonStaffSystem m_OffSeason;
        private EntityQuery m_HotelQuery;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Destroyed> m_DestroyedRO;

        private readonly List<Entity> m_Tops = new List<Entity>(16), m_TopSigns = new List<Entity>(16);
        private readonly Dictionary<Entity, Entity> m_SignOf = new Dictionary<Entity, Entity>(16);   // the running job's lodges
        private NativeList<Entity> m_Lodges;
        private NativeList<Row> m_Rows;
        private NativeParallelHashMap<Entity, Walk> m_Walks;      // the last search, by hotel building
        private NativeParallelHashMap<Entity, WalkTo> m_Nodes;    // the search's own
        private NativeList<Entity> m_Queue;
        private NativeParallelHashMap<Entity, Entity> m_Custody;
        private NativeArray<ulong> m_Key;     // [0] the last search's key, [1] searches of this load
        private JobHandle m_Job;
        private bool m_InFlight, m_Game, m_Disabled;
        private int m_Frames, m_WatchedAt = int.MinValue;
        private ErrorLatch m_Error;
        private List<SkiHotel> m_Hotels = new List<SkiHotel>(16), m_Next = new List<SkiHotel>(16);
        private int m_LoggedSearches;

        /// <summary>++ when a row changed.</summary>
        internal int Revision { get; private set; }

        /// <summary>++ when a hotel joined, left or changed its ski area. Guests and rooms do not move it (the outlines follow this one).</summary>
        internal int BelongRevision { get; private set; }

        /// <summary>The first rows since the load are in.</summary>
        internal bool Known { get; private set; }

        /// <summary>The first rows are still to come. False when the search is off after an error: nobody waits for it.</summary>
        internal bool Pending => m_Game && !m_Disabled && !Known;

        /// <summary>Every hotel of the city, by entity.</summary>
        internal IReadOnlyList<SkiHotel> Hotels => m_Hotels;

        /// <summary>Somebody looks at the hotels this frame.</summary>
        internal void Watch() => m_WatchedAt = UnityEngine.Time.frameCount;

        internal bool TryGet(Entity building, out SkiHotel hotel)
        {
            for (int i = 0; i < m_Hotels.Count; i++)
                if (m_Hotels[i].Building == building)
                {
                    hotel = m_Hotels[i];
                    return true;
                }
            hotel = default;
            return false;
        }

        /// <summary>The hotels of one ski area together. False: it has none, or they are not known yet.</summary>
        internal bool Totals(Entity sign, out int hotels, out int rooms, out int rented, out int people)
        {
            hotels = rooms = rented = people = 0;
            for (int i = 0; i < m_Hotels.Count; i++)
            {
                if (m_Hotels[i].Sign != sign || sign == Entity.Null)
                    continue;
                hotels++;
                rooms += m_Hotels[i].Rooms;
                rented += m_Hotels[i].Rented;
                people += m_Hotels[i].People;
            }
            return hotels > 0;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_HotelQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LodgingProvider>(), ComponentType.ReadOnly<PropertyRenter>(), ComponentType.ReadOnly<Renter>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_DestroyedRO = GetComponentLookup<Destroyed>(isReadOnly: true);
            // FIRSTSYNC (tools/check-first-sync.js): the job's types, taken here
            GetComponentTypeHandle<LodgingProvider>(isReadOnly: true);
            GetComponentTypeHandle<PropertyRenter>(isReadOnly: true);
            GetBufferTypeHandle<Renter>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            GetComponentLookup<BuildingData>(isReadOnly: true);
            GetComponentLookup<Edge>(isReadOnly: true);
            GetComponentLookup<Curve>(isReadOnly: true);
            GetComponentLookup<Game.Net.PedestrianLane>(isReadOnly: true);
            GetComponentLookup<CurrentBuilding>(isReadOnly: true);
            GetBufferLookup<ConnectedEdge>(isReadOnly: true);
            GetBufferLookup<ConnectedNode>(isReadOnly: true);
            GetBufferLookup<Game.Net.SubLane>(isReadOnly: true);
            GetBufferLookup<HouseholdCitizen>(isReadOnly: true);
            m_Lodges = new NativeList<Entity>(16, Allocator.Persistent);
            m_Rows = new NativeList<Row>(32, Allocator.Persistent);
            m_Walks = new NativeParallelHashMap<Entity, Walk>(64, Allocator.Persistent);
            m_Nodes = new NativeParallelHashMap<Entity, WalkTo>(512, Allocator.Persistent);
            m_Queue = new NativeList<Entity>(512, Allocator.Persistent);
            m_Custody = new NativeParallelHashMap<Entity, Entity>(256, Allocator.Persistent);
            m_Key = new NativeArray<ulong>(2, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiHotelSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Job.Complete();
            m_Lodges.Dispose();
            m_Rows.Dispose();
            m_Walks.Dispose();
            m_Nodes.Dispose();
            m_Queue.Dispose();
            m_Custody.Dispose();
            m_Key.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Job.Complete();   // the old city's rows
            m_InFlight = m_Game = Known = false;
            m_Hotels.Clear();
            m_Walks.Clear();
            m_Key[0] = m_Key[1] = 0;
            m_LoggedSearches = 0;
            Revision++;
            BelongRevision++;
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = false;
            m_Frames = PollFrames;
            if (m_Game)
                SkiLog.Armed("Hotels", $"Hotels: ARMED - a hotel within a {HotelWalkRules.WalkM:F0} m walk of a road lodge belongs to its ski area; " +
                                       "read while the hub, a card or the bridge asks");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiHotelSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                if (m_InFlight)
                {
                    if (!m_Job.IsCompleted)
                        return;
                    m_Job.Complete();   // finished: this only releases the handle
                    m_InFlight = false;
                    Harvest();
                }
                m_Frames++;
                if (m_Frames < PollFrames || UnityEngine.Time.frameCount - m_WatchedAt > 2 || m_Attractiveness.RecomputeCount == 0)
                    return;
                m_Frames = 0;
                Schedule();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiHotelSystem), " - no hotel list until the next game load (nothing else depends on it). Please report this stack", e);
            }
        }

        private void Schedule()
        {
            m_BuildingRO.Update(this);
            m_PrefabRO.Update(this);
            m_DestroyedRO.Update(this);
            m_Lodges.Clear();
            m_SignOf.Clear();
            m_Attractiveness.CopyTopLevelLinks(m_Tops, m_TopSigns);
            IReadOnlyDictionary<Entity, LodgeDef> defs = m_Catalog.LodgeDefs;
            for (int i = 0; i < m_Tops.Count; i++)
            {
                Entity lodge = m_Tops[i];
                if (m_TopSigns[i] == Entity.Null || !m_PrefabRO.TryGetComponent(lodge, out PrefabRef prefab) || !defs.TryGetValue(prefab.m_Prefab, out LodgeDef def) ||
                    m_DestroyedRO.HasComponent(lodge) || !m_BuildingRO.TryGetComponent(lodge, out Building b) ||
                    !LodgeSupplyRule.IsRoadLodge(def.RoadRule, b.m_RoadEdge != Entity.Null) ||
                    (BuildingUtils.CheckOption(b, BuildingOption.Inactive) && !m_OffSeason.IsClosedByResort(lodge)))   // switched off by the player; one the season closed opens again
                    continue;
                m_Lodges.Add(lodge);
                m_SignOf[lodge] = m_TopSigns[i];
            }
            m_Riders.CopyDayCustody(m_Custody);
            NativeList<ArchetypeChunk> chunks = m_HotelQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            m_Job = new HotelJob
            {
                Chunks = chunks,
                LodgingType = GetComponentTypeHandle<LodgingProvider>(isReadOnly: true),
                RenterOfType = GetComponentTypeHandle<PropertyRenter>(isReadOnly: true),
                GuestsType = GetBufferTypeHandle<Renter>(isReadOnly: true),
                Members = GetBufferLookup<HouseholdCitizen>(isReadOnly: true),
                Inside = GetComponentLookup<CurrentBuilding>(isReadOnly: true),
                Buildings = m_BuildingRO,
                Prefabs = m_PrefabRO,
                Transforms = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true),
                Lots = GetComponentLookup<BuildingData>(isReadOnly: true),
                Lodges = m_Lodges.AsArray(),
                Custody = m_Custody,
                NetVersion = EntityManager.GetComponentOrderVersion<Edge>(),
                Net = new WalkNet
                {
                    Edges = GetComponentLookup<Edge>(isReadOnly: true),
                    Curves = GetComponentLookup<Curve>(isReadOnly: true),
                    Peds = GetComponentLookup<Game.Net.PedestrianLane>(isReadOnly: true),
                    Connected = GetBufferLookup<ConnectedEdge>(isReadOnly: true),
                    Middles = GetBufferLookup<ConnectedNode>(isReadOnly: true),
                    Lanes = GetBufferLookup<Game.Net.SubLane>(isReadOnly: true),
                    Nodes = m_Nodes,
                    Queue = m_Queue,
                },
                Walks = m_Walks,
                Rows = m_Rows,
                Key = m_Key,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_Job);
            Dependency = m_Job;
            m_InFlight = true;
        }

        private static readonly Comparison<SkiHotel> s_Order = (a, b) => a.Building.CompareTo(b.Building);

        private void Harvest()
        {
            m_Next.Clear();
            for (int i = 0; i < m_Rows.Length; i++)
            {
                Row r = m_Rows[i];
                var hotel = new SkiHotel { Building = r.Building, Lodge = r.Lodge, WalkM = r.WalkM, Rooms = r.Rooms, Rented = r.Rented, People = r.People, Skiing = r.Skiing };
                if (m_Attractiveness.TryGetMergedView(r.Building, out SkiResortAttractivenessSystem.MergedView view) && MergeRules.InArea(view.State) && view.Sign != Entity.Null)
                    hotel.Sign = view.Sign;
                else if (r.Lodge != Entity.Null && m_SignOf.TryGetValue(r.Lodge, out Entity sign))
                    hotel.Sign = sign;
                m_Next.Add(hotel);
            }
            m_Next.Sort(s_Order);
            bool same = Known && m_Next.Count == m_Hotels.Count;
            for (int i = 0; same && i < m_Next.Count; i++)
                same = Same(m_Next[i], m_Hotels[i]);
            Known = true;
            if (!same)
            {
                if (!SameBelong(m_Next, m_Hotels))
                    BelongRevision++;
                (m_Hotels, m_Next) = (m_Next, m_Hotels);
                Revision++;
            }
            if ((int)m_Key[1] != m_LoggedSearches)
            {
                m_LoggedSearches = (int)m_Key[1];
                int belong = 0;
                for (int i = 0; i < m_Hotels.Count; i++)
                    belong += m_Hotels[i].Sign != Entity.Null ? 1 : 0;
                SkiLog.OnChange("Hotels", $"Hotels: {belong} of {m_Hotels.Count} hotel(s) belong to a ski area ({m_Lodges.Length} road lodge(s), " +
                                          $"{m_Nodes.Count().ToString(CultureInfo.InvariantCulture)} net node(s) within the walk)");
            }
        }

        /// <summary>The same hotels in the same ski areas. Both lists are in s_Order.</summary>
        private static bool SameBelong(List<SkiHotel> a, List<SkiHotel> b)
        {
            int i = 0, j = 0;
            while (true)
            {
                while (i < a.Count && a[i].Sign == Entity.Null)
                    i++;
                while (j < b.Count && b[j].Sign == Entity.Null)
                    j++;
                if (i == a.Count || j == b.Count)
                    return i == a.Count && j == b.Count;
                if (a[i].Building != b[j].Building || a[i].Sign != b[j].Sign)
                    return false;
                i++;
                j++;
            }
        }

        private static bool Same(in SkiHotel a, in SkiHotel b) =>
            a.Building == b.Building && a.Sign == b.Sign && a.Lodge == b.Lodge && a.WalkM == b.WalkM && a.Rooms == b.Rooms && a.Rented == b.Rented &&
            a.People == b.People && a.Skiing == b.Skiing;

        /// <summary>The city's net as the search sees it: a piece is walkable with a sidewalk or path lane along it.</summary>
        private struct WalkNet : IWalkNet<Entity, Entity>
        {
            [ReadOnly] public ComponentLookup<Edge> Edges;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            [ReadOnly] public ComponentLookup<Game.Net.PedestrianLane> Peds;
            [ReadOnly] public BufferLookup<ConnectedEdge> Connected;
            [ReadOnly] public BufferLookup<ConnectedNode> Middles;
            [ReadOnly] public BufferLookup<Game.Net.SubLane> Lanes;
            public NativeParallelHashMap<Entity, WalkTo> Nodes;
            public NativeList<Entity> Queue;
            public int Head;

            public int EdgesAt(Entity node) => Connected.TryGetBuffer(node, out DynamicBuffer<ConnectedEdge> edges) ? edges.Length : 0;

            public bool Edge(Entity node, int i, out Entity edge, out float at)
            {
                edge = Connected[node][i].m_Edge;
                at = 0f;
                if (!Walkable(edge) || !Edges.TryGetComponent(edge, out Edge ends))
                    return false;
                if (ends.m_Start == node)
                    return true;
                if (ends.m_End == node)
                {
                    at = 1f;
                    return true;
                }
                if (!Middles.TryGetBuffer(edge, out DynamicBuffer<ConnectedNode> middles))
                    return false;
                for (int m = 0; m < middles.Length; m++)
                    if (middles[m].m_Node == node)
                    {
                        at = middles[m].m_CurvePosition;
                        return true;
                    }
                return false;
            }

            public bool Walkable(Entity edge)
            {
                if (!Curves.HasComponent(edge) || !Lanes.TryGetBuffer(edge, out DynamicBuffer<Game.Net.SubLane> lanes))
                    return false;
                const PedestrianLaneFlags other = PedestrianLaneFlags.Crosswalk | PedestrianLaneFlags.OnWater | PedestrianLaneFlags.SideConnection;
                for (int i = 0; i < lanes.Length; i++)
                    if (Peds.TryGetComponent(lanes[i].m_SubLane, out Game.Net.PedestrianLane ped) && (ped.m_Flags & other) == 0)
                        return true;
                return false;
            }

            public float Length(Entity edge) => Curves.TryGetComponent(edge, out Curve c) ? c.m_Length : 0f;

            public int NodesOn(Entity edge) => 2 + (Middles.TryGetBuffer(edge, out DynamicBuffer<ConnectedNode> middles) ? middles.Length : 0);

            public Entity NodeOn(Entity edge, int i, out float at)
            {
                if (i < 2)
                {
                    at = i;
                    Edges.TryGetComponent(edge, out Edge ends);
                    return i == 0 ? ends.m_Start : ends.m_End;
                }
                ConnectedNode middle = Middles[edge][i - 2];
                at = middle.m_CurvePosition;
                return middle.m_Node;
            }

            public bool Known(Entity node, out WalkTo to) => Nodes.TryGetValue(node, out to);

            public void Keep(Entity node, in WalkTo to)
            {
                Nodes[node] = to;
                Queue.Add(node);
            }

            public bool Next(out Entity node)
            {
                node = Head < Queue.Length ? Queue[Head] : Entity.Null;
                return Head++ < Queue.Length;
            }
        }

        [BurstCompile]
        private struct HotelJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public ComponentTypeHandle<LodgingProvider> LodgingType;
            [ReadOnly] public ComponentTypeHandle<PropertyRenter> RenterOfType;
            [ReadOnly] public BufferTypeHandle<Renter> GuestsType;
            [ReadOnly] public BufferLookup<HouseholdCitizen> Members;
            [ReadOnly] public ComponentLookup<CurrentBuilding> Inside;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<BuildingData> Lots;
            [ReadOnly] public NativeArray<Entity> Lodges;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> Custody;
            public int NetVersion;
            public WalkNet Net;
            public NativeParallelHashMap<Entity, Walk> Walks;
            public NativeList<Row> Rows;
            public NativeArray<ulong> Key;

            public void Execute()
            {
                Rows.Clear();
                for (int c = 0; c < Chunks.Length; c++)
                {
                    NativeArray<LodgingProvider> lodging = Chunks[c].GetNativeArray(ref LodgingType);
                    NativeArray<PropertyRenter> renters = Chunks[c].GetNativeArray(ref RenterOfType);
                    BufferAccessor<Renter> guests = Chunks[c].GetBufferAccessor(ref GuestsType);
                    for (int i = 0; i < lodging.Length; i++)
                        Add(renters[i].m_Property, lodging[i].m_FreeRooms, guests[i]);
                }
                ulong key = math.hash(new int2(NetVersion, Lodges.Length)) | 1ul;
                for (int i = 0; i < Lodges.Length; i++)
                    key += DoorKey(Lodges[i], 3u) * (ulong)(i + 1);
                for (int i = 0; i < Rows.Length; i++)
                    key += DoorKey(Rows[i].Building, 7u);   // a sum: the chunk order does not count
                if (key != Key[0])
                {
                    Search();
                    Key[0] = key;
                    Key[1]++;
                }
                for (int i = 0; i < Rows.Length; i++)
                {
                    Row r = Rows[i];
                    bool near = Walks.TryGetValue(r.Building, out Walk walk);
                    r.Lodge = near ? walk.Lodge : Entity.Null;
                    r.WalkM = near ? walk.Meters : -1f;
                    Rows[i] = r;
                }
            }

            /// <summary>One hotel company. Two in one building are one hotel.</summary>
            private void Add(Entity building, int free, DynamicBuffer<Renter> parties)
            {
                if (building == Entity.Null || !Buildings.HasComponent(building))
                    return;
                int at = 0;
                while (at < Rows.Length && Rows[at].Building != building)
                    at++;
                if (at == Rows.Length)
                    Rows.Add(new Row { Building = building });
                Row r = Rows[at];
                r.Rented += parties.Length;
                r.Rooms += parties.Length + math.max(0, free);
                for (int p = 0; p < parties.Length; p++)
                {
                    if (!Members.TryGetBuffer(parties[p].m_Renter, out DynamicBuffer<HouseholdCitizen> members))
                        continue;
                    r.People += members.Length;
                    for (int m = 0; m < members.Length; m++)
                    {
                        Entity citizen = members[m].m_Citizen;
                        if (Custody.ContainsKey(citizen) || (Inside.TryGetComponent(citizen, out CurrentBuilding inside) && Lodges.Contains(inside.m_CurrentBuilding)))
                            r.Skiing++;
                    }
                }
                Rows[at] = r;
            }

            private ulong DoorKey(Entity building, uint salt)
            {
                Buildings.TryGetComponent(building, out Building b);
                Transforms.TryGetComponent(building, out Game.Objects.Transform t);
                uint low = math.hash(new uint4((uint)building.Index, (uint)building.Version, (uint)b.m_RoadEdge.Index, salt));
                uint high = math.hash(new uint4(math.asuint(b.m_CurvePosition), math.asuint(t.m_Position.x), math.asuint(t.m_Position.z), low));
                return ((ulong)high << 32) | low;
            }

            private bool TryDoor(Entity building, out Door door)
            {
                door = default;
                if (!Buildings.TryGetComponent(building, out Building b) || b.m_RoadEdge == Entity.Null || !Net.Curves.TryGetComponent(b.m_RoadEdge, out Curve curve) ||
                    !Transforms.TryGetComponent(building, out Game.Objects.Transform t) || !Prefabs.TryGetComponent(building, out PrefabRef prefab) ||
                    !Lots.TryGetComponent(prefab.m_Prefab, out BuildingData lot))
                    return false;
                door.Edge = b.m_RoadEdge;
                door.At = math.saturate(b.m_CurvePosition);
                door.Access = HotelWalkRules.Access(BuildingUtils.CalculateFrontPosition(t, lot.m_LotSize.y).xz, MathUtils.Position(curve.m_Bezier, door.At).xz);
                return true;
            }

            private void Search()
            {
                Walks.Clear();
                Net.Nodes.Clear();
                Net.Queue.Clear();
                Net.Head = 0;
                var doors = new NativeArray<Door>(Lodges.Length, Allocator.Temp);
                for (int l = 0; l < Lodges.Length; l++)
                {
                    if (!TryDoor(Lodges[l], out Door door))
                        continue;
                    doors[l] = door;
                    HotelWalkRules.Seed<WalkNet, Entity, Entity>(ref Net, door.Edge, door.At, door.Access, l);
                }
                HotelWalkRules.Run<WalkNet, Entity, Entity>(ref Net);
                for (int i = 0; i < Rows.Length; i++)
                {
                    if (!TryDoor(Rows[i].Building, out Door door))
                        continue;
                    WalkTo best = HotelWalkRules.Reach<WalkNet, Entity, Entity>(ref Net, door.Edge, door.At, door.Access);
                    for (int l = 0; l < doors.Length; l++)
                        if (doors[l].Edge == door.Edge && door.Edge != Entity.Null && Net.Walkable(door.Edge))
                            best = HotelWalkRules.Shorter(best, HotelWalkRules.OnSamePiece(doors[l].At, doors[l].Access, door.At, door.Access, Net.Length(door.Edge), l));
                    if (best.Lodge >= 0 && best.Meters <= HotelWalkRules.WalkM)
                        Walks[Rows[i].Building] = new Walk { Lodge = Lodges[best.Lodge], Meters = best.Meters };
                }
                doors.Dispose();
            }
        }
    }
}
