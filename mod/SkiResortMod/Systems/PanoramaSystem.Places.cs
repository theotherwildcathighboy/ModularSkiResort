// PanoramaSystem.Places.cs - the trail map's places scan.
// The hub hands the area's own places (our lodges, school, patrol huts, depot: PanoramaPlaces records) and the base anchor (RequestPlaces).
// One Burst job (PlacesScanJob, on this system's Dependency, as the snapshot) then finds the vanilla places near them:
//   - buildings in the static search tree inside PanoramaPlaces.ScanBox: a Hospital (Medical), a renter with LodgingProvider (Lodging), a
//     restroom prefab (Restroom: the Park Adventures DLC names, resolved once per load with one Info line "found N of 5"; none without the DLC, no error);
//     our own prefabs (the catalog's sets) are skipped,
//   - passenger transit stops (TransportStop with the prefab's TransportStopData: Bus, or Train / Tram / Subway as Train), deduped within
//     PanoramaPlaces.StopDedupeM,
//   and keeps each by PanoramaPlaces.KeptFacts (near a road lodge; a restroom near any lodge or the base).
// The result (ScannedPlaces, PlacesRevision) feeds the Plan's rows and the panorama's input (the hub adds it with AddPlace). The scan runs
// when the request changes and every PlacesRefreshFrames while the map asks (KeepPlaces), never per frame; a job scheduled in one frame is
// read in a later one (no wait). The layout guard switches this system off with its other jobs: then there is no scan and no vanilla place.
// Cost: one "[cost] places scan" line, the first scan of each load always, every later scan with Measurement diagnostics on (main-thread
// schedule and read ms, records in and kept, and how long until the job was seen done: it shares the system's Dependency).
// Never saved: nothing here reads or writes save data.

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public partial class PanoramaSystem
    {
        /// <summary>A scan of an unchanged request repeats after this many frames while the map asks (vanilla buildings and stops change).</summary>
        public const int PlacesRefreshFrames = 600;
        /// <summary>The map asks while KeepPlaces came within this many frames.</summary>
        private const int PlacesAliveFrames = 30;

        private NativeParallelHashSet<Entity> m_Restrooms, m_OurPrefabs;
        private EntityQuery m_StopQuery;
        private NativeList<float> m_PlaceBuf;
        private JobHandle m_PlaceHandle;
        private bool m_PlaceInFlight, m_PlaceDirty, m_PlaceRequested, m_PlacesOff, m_RestroomsRead;
        private int m_PlaceFrame = int.MinValue, m_PlaceAlive = int.MinValue, m_PlaceResortCount;
        private long m_PlaceHash, m_PlaceFlightHash, m_ScannedHash;
        // the [cost] line: scans this load, the schedule stamp, its main-thread ms, and the frame it was scheduled in
        private int m_PlaceScans, m_PlaceSchedFrame;
        private long m_PlaceSchedAt;
        private double m_PlaceSchedMs;
        private float4 m_PlaceBase;
        private readonly List<float> m_PlaceReq = new List<float>();

        /// <summary>The vanilla and transit places of the last scan (PanoramaPlaces.PlaceStride records, world).</summary>
        internal float[] ScannedPlaces { get; private set; } = new float[0];

        /// <summary>Moves when ScannedPlaces changed (the hub's map signature).</summary>
        internal int PlacesRevision { get; private set; }

        /// <summary>ScannedPlaces answers the hub's current request (false while a changed request waits for its scan: the hub then adds no
        /// vanilla place, never another area's).</summary>
        internal bool ScannedCurrent => m_PlaceRequested && m_ScannedHash == m_PlaceHash;

        private void CreatePlaces()
        {
            m_StopQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Routes.TransportStop>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            IJobExtensions.EarlyJobInit<PlacesScanJob>();
        }

        /// <summary>Our own prefabs (skipped by the scan) and, if the load did not resolve them yet, the restroom prefabs. Once per load
        /// (ReadPrefabs).</summary>
        private void ReadPlacePrefabs(SkiPrefabCatalogSystem catalog)
        {
            if (!m_OurPrefabs.IsCreated)
                m_OurPrefabs = new NativeParallelHashSet<Entity>(64, Allocator.Persistent);
            m_OurPrefabs.Clear();
            if (catalog != null)
            {
                foreach (HashSet<Entity> set in new[] { catalog.LodgePrefabSet, catalog.SchoolPrefabSet, catalog.PatrolPrefabSet, catalog.DepotPrefabSet,
                             catalog.SignPrefabSet, catalog.StationPrefabSet, catalog.CannonPrefabSet })
                    if (set != null)
                        foreach (Entity e in set)
                            m_OurPrefabs.Add(e);
            }
            if (!m_RestroomsRead)
                ResolveRestroomPrefabs();
        }

        /// <summary>The restroom prefabs that loaded (name set + the Amenities check), with one Info line every load: "found N of 5". N = 0 is
        /// the normal line without the DLC (no WARN); a renamed DLC prefab shows as a lower N in field logs instead of silently missing
        /// restrooms. At OnGameLoadingComplete; ReadPlacePrefabs catches a load that skipped it.</summary>
        private void ResolveRestroomPrefabs()
        {
            if (!m_Restrooms.IsCreated)
                m_Restrooms = new NativeParallelHashSet<Entity>(8, Allocator.Persistent);
            m_PlaceHandle.Complete();   // a scan in flight reads the set (none at a load; once per load)
            m_Restrooms.Clear();
            m_RestroomsRead = true;
            // Park Adventures DLC: absent = TryGetPrefab false for each name, an empty set, no Restroom bit ever, no error
            int found = PanoramaPlaces.ResolveRestrooms(name =>
            {
                // PrefabID name-only: vanilla (Park Adventures DLC building prefabs; absent DLC = no match)
                if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(BuildingPrefab), name), out PrefabBase p) || p == null)
                    return false;
                Entity e = m_PrefabSystem.GetEntity(p);
                if (!EntityManager.TryGetComponent(e, out LeisureProviderData lp) || lp.m_LeisureType != Game.Agents.LeisureType.Amenities)
                    return false;   // a prefab of that name that is no amenity: not a restroom
                m_Restrooms.Add(e);
                return true;
            });
            Mod.Log.Info($"{Tag} places: restroom prefabs found {found} of {PanoramaPlaces.RestroomPrefabs.Length} (Park Adventures)");
        }

        /// <summary>The hub's request: the area's own places (PlaceStride records of KindResort) and the base anchor (x, z, m, w = 1). A changed
        /// request scans in this system's next update; the same request only keeps the refresh going.</summary>
        internal void RequestPlaces(List<float> resort, float4 baseAt)
        {
            if (!Enabled)
                return;
            long h = PanoramaPlaces.HashSeed;
            foreach (float v in resort)
                h = PanoramaPlaces.Mix(h, v);
            h = PanoramaPlaces.Mix(PanoramaPlaces.Mix(PanoramaPlaces.Mix(PanoramaPlaces.Mix(h, baseAt.x), baseAt.y), baseAt.z), baseAt.w);
            m_PlaceAlive = UnityEngine.Time.frameCount;
            if (m_PlaceRequested && h == m_PlaceHash)
                return;
            m_PlaceHash = h;
            m_PlaceReq.Clear();
            m_PlaceReq.AddRange(resort);
            m_PlaceBase = baseAt;
            m_PlaceRequested = true;
            m_PlaceDirty = true;
        }

        /// <summary>The map is open and asks for places (each frame from the hub): the refresh keeps going.</summary>
        internal void KeepPlaces() => m_PlaceAlive = UnityEngine.Time.frameCount;

        /// <summary>One step a frame (OnUpdate): reads a finished scan, schedules a due one. A failure logs one line and turns the scan off
        /// for this load (the map shows our places only).</summary>
        private void PlacesStep()
        {
            if (m_PlacesOff)
                return;
            try
            {
                PlacesStepInner();
            }
            catch (Exception e)
            {
                m_PlacesOff = true;
                m_PlaceRequested = false;
                Mod.Log.Warn($"{Tag} places scan off for this load: {e.GetType().Name}: {e.Message}. The map shows the resort's own places.");
            }
        }

        private void PlacesStepInner()
        {
            int frame = UnityEngine.Time.frameCount;
            if (m_PlaceInFlight)
            {
                if (!m_PlaceHandle.IsCompleted)
                    return;
                long seenAt = System.Diagnostics.Stopwatch.GetTimestamp();
                m_PlaceHandle.Complete();
                m_PlaceInFlight = false;
                int from = m_PlaceResortCount * PanoramaPlaces.PlaceStride;
                int n = math.max(0, m_PlaceBuf.Length - from);
                var next = new float[n];
                for (int i = 0; i < n; i++)
                    next[i] = m_PlaceBuf[from + i];
                if (!SameFloats(next, ScannedPlaces) || m_ScannedHash != m_PlaceFlightHash)
                {
                    ScannedPlaces = next;
                    m_ScannedHash = m_PlaceFlightHash;
                    PlacesRevision++;
                }
                m_PlaceScans++;
                if (m_PlaceScans == 1 || SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    LogPlacesCost(n / PanoramaPlaces.PlaceStride, SkiFrameCost.TicksMs(seenAt - m_PlaceSchedAt), SkiFrameCost.Ms(seenAt), frame);
            }
            if (!m_PlaceRequested || (long)frame - m_PlaceAlive > PlacesAliveFrames)
                return;
            if (!m_PlaceDirty && (long)frame - m_PlaceFrame < PlacesRefreshFrames)
                return;
            ReadPrefabs();
            m_PlaceSchedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            m_PlaceSchedFrame = frame;
            m_PlaceDirty = false;
            m_PlaceFrame = frame;
            m_PlaceFlightHash = m_PlaceHash;
            if (!m_PlaceBuf.IsCreated)
                m_PlaceBuf = new NativeList<float>(256, Allocator.Persistent);
            m_PlaceBuf.Clear();
            foreach (float v in m_PlaceReq)
                m_PlaceBuf.Add(v);
            m_PlaceResortCount = m_PlaceReq.Count / PanoramaPlaces.PlaceStride;
            NativeQuadTree<Entity, QuadTreeBoundsXZ> search = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle searchDeps);
            NativeList<ArchetypeChunk> stops = m_StopQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle stopDeps);
            JobHandle job = new PlacesScanJob
            {
                Search = search,
                StopChunks = stops,
                EntityType = GetEntityTypeHandle(),
                Transforms = GetComponentLookup<Game.Objects.Transform>(true),
                Prefabs = GetComponentLookup<PrefabRef>(true),
                Buildings = GetComponentLookup<Game.Buildings.Building>(true),
                Geometry = GetComponentLookup<ObjectGeometryData>(true),
                Hospitals = GetComponentLookup<Game.Buildings.Hospital>(true),
                Renters = GetBufferLookup<Game.Buildings.Renter>(true),
                Lodging = GetComponentLookup<Game.Companies.LodgingProvider>(true),
                StopData = GetComponentLookup<TransportStopData>(true),
                Restrooms = m_Restrooms,
                Ours = m_OurPrefabs,
                BaseAt = m_PlaceBase,
                ResortCount = m_PlaceResortCount,
                Places = m_PlaceBuf,
            }.Schedule(JobHandle.CombineDependencies(Dependency, searchDeps, stopDeps));
            m_ObjectSearch.AddStaticSearchTreeReader(job);
            stops.Dispose(job);
            Dependency = job;
            m_PlaceHandle = job;
            m_PlaceInFlight = true;
            m_PlaceSchedMs = SkiFrameCost.Ms(m_PlaceSchedAt);
        }

        /// <summary>The places scan's [cost] line (see the header): the first scan of a load always, later ones with Measurement diagnostics.</summary>
        private void LogPlacesCost(int kept, double untilSeenMs, double readMs, int frame)
        {
            int stops = m_StopQuery.CalculateEntityCountWithoutFiltering();
            Mod.Log.Info(FormattableString.Invariant(
                $"{Tag} [cost] places scan {m_PlaceScans} of the load: {m_PlaceResortCount} resort place(s) in, {kept} vanilla / transit kept, ") +
                FormattableString.Invariant($"{stops} transit stop(s) in the city; main thread: schedule {m_PlaceSchedMs:F2} ms, read {readMs:F2} ms; ") +
                FormattableString.Invariant($"seen done {untilSeenMs:F0} ms over {frame - m_PlaceSchedFrame} frame(s) after the schedule (shares the Dependency)"));
        }

        private static bool SameFloats(float[] a, float[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        /// <summary>A load: the scan in flight completes and the last city's places go.</summary>
        private void ResetPlaces()
        {
            m_PlaceHandle.Complete();
            m_PlaceInFlight = false;
            m_PlaceRequested = false;
            m_PlaceDirty = false;
            m_PlacesOff = false;
            m_RestroomsRead = false;   // prefab sets can change between loads
            m_PlaceScans = 0;
            m_ScannedHash = 0;
            m_PlaceReq.Clear();
            if (ScannedPlaces.Length > 0)
            {
                ScannedPlaces = new float[0];
                PlacesRevision++;
            }
        }

        private void DisposePlaces()
        {
            m_PlaceHandle.Complete();
            m_PlaceInFlight = false;
            if (m_PlaceBuf.IsCreated) m_PlaceBuf.Dispose();
            if (m_Restrooms.IsCreated) m_Restrooms.Dispose();
            if (m_OurPrefabs.IsCreated) m_OurPrefabs.Dispose();
        }

        /// <summary>The scan: Places holds the request's ResortCount records; the kept vanilla and transit records are appended (at most
        /// PanoramaPlaces.MaxPlaces in all).</summary>
        [BurstCompile]
        private struct PlacesScanJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Search;
            [ReadOnly] public NativeList<ArchetypeChunk> StopChunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public ComponentLookup<Game.Buildings.Hospital> Hospitals;
            [ReadOnly] public BufferLookup<Game.Buildings.Renter> Renters;
            [ReadOnly] public ComponentLookup<Game.Companies.LodgingProvider> Lodging;
            [ReadOnly] public ComponentLookup<TransportStopData> StopData;
            [ReadOnly] public NativeParallelHashSet<Entity> Restrooms, Ours;
            public float4 BaseAt;
            public int ResortCount;
            public NativeList<float> Places;

            public void Execute()
            {
                var pl = new PanoLF { L = Places };
                if (!PanoramaPlaces.ScanBox(ref pl, ResortCount, BaseAt, out float4 box))
                    return;
                var found = new NativeList<Entity>(256, Allocator.Temp);
                var it = new XzBoxCollector(new Bounds2(box.xy, box.zw), found) { Only = BoundsMask.HasLot };   // buildings only, no tree and no street lamp
                Search.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                {
                    Entity e = found[i];
                    if (!Buildings.HasComponent(e) || !Transforms.TryGetComponent(e, out Game.Objects.Transform tf) ||
                        !Prefabs.TryGetComponent(e, out PrefabRef pr) || Ours.Contains(pr.m_Prefab))
                        continue;
                    bool lodging = false;
                    if (Renters.TryGetBuffer(e, out DynamicBuffer<Game.Buildings.Renter> renters))
                        for (int k = 0; k < renters.Length && !lodging; k++)
                            lodging = Lodging.HasComponent(renters[k].m_Renter);
                    int facts = PanoramaPlaces.VanillaFacts(Hospitals.HasComponent(e), lodging, Restrooms.Contains(pr.m_Prefab));
                    if (facts == 0)
                        continue;
                    float2 c = tf.m_Position.xz;
                    float hM = 0f;
                    if (Geometry.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
                    {
                        c = (tf.m_Position + math.rotate(tf.m_Rotation, new float3(MathUtils.Center(g.m_Bounds).x, 0f, MathUtils.Center(g.m_Bounds).z))).xz;
                        hM = g.m_Size.y;
                    }
                    PanoramaPlaces.NearDistances(ref pl, ResortCount, c, BaseAt, out float dRoad, out float dNear);
                    facts = PanoramaPlaces.KeptFacts(facts, dRoad, dNear);
                    if (facts != 0 && !PanoramaPlaces.AddPlace(ref pl, 0, PanoramaPlaces.KindVanilla, c, facts, 0, hM))
                        break;
                }
                found.Dispose();
                int first = Places.Length / PanoramaPlaces.PlaceStride;
                for (int ci = 0; ci < StopChunks.Length; ci++)
                {
                    NativeArray<Entity> stops = StopChunks[ci].GetNativeArray(EntityType);
                    for (int i = 0; i < stops.Length; i++)
                    {
                        Entity e = stops[i];
                        if (!Transforms.TryGetComponent(e, out Game.Objects.Transform tf))
                            continue;
                        float2 p = tf.m_Position.xz;
                        if (p.x < box.x || p.y < box.y || p.x > box.z || p.y > box.w || !Prefabs.TryGetComponent(e, out PrefabRef pr) || !StopData.TryGetComponent(pr.m_Prefab, out TransportStopData sd))
                            continue;
                        int fact = PanoramaPlaces.TransitFact((int)sd.m_TransportType, sd.m_PassengerTransport);
                        if (fact == 0)
                            continue;
                        PanoramaPlaces.NearDistances(ref pl, ResortCount, p, BaseAt, out float dRoad, out float dNear);
                        if (PanoramaPlaces.KeptFacts(fact, dRoad, dNear) == 0 || PanoramaPlaces.StopKnown(ref pl, first, p, fact))
                            continue;
                        if (!PanoramaPlaces.AddPlace(ref pl, 0, PanoramaPlaces.KindTransit, p, fact, 0, 0f))
                            return;
                    }
                }
            }
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakePlacesTypes()
        {
            GetComponentLookup<Game.Buildings.Hospital>(isReadOnly: true);
            GetBufferLookup<Game.Buildings.Renter>(isReadOnly: true);
            GetComponentLookup<Game.Companies.LodgingProvider>(isReadOnly: true);
            GetComponentLookup<TransportStopData>(isReadOnly: true);
        }
    }
}
