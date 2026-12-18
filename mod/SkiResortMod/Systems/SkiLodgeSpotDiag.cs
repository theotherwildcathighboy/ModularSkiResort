// Read-only diagnostic: the spawn spots the engine registered for every lodge ("Lodge [spots]"). It changes nothing (no command
// buffer, component write or prefab touch). Every read is guarded. Mod.cs: UpdateAt<SkiLodgeSpotDiag>(GameSimulation), not
// load-bearing.
// Output: one INFO line at every Game-mode load. It holds:
// - the registered count per lodge: spawn / hangaround / parking,
// - how many spawn entries are seats and how many are linked to a lane,
// - then the sign's totals.
// With Measurement diagnostics on, the system polls the signature every PollFrames (a whole-city building scan; off by default).
// It writes the line again when the signature changes (at most MaxChangeLines per load).
// The hub dev-tab dump (SkiResortHubUISystem.DumpToLog) adds a header per lodge and a line per spot. Positions are in the
// lodge's frame (+Z = road side, the frame the prefab JSON rows use).
// Engine notes: EngineNotes/SkiLodgeSpotDiag.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using ObjActivityLocation = Game.Objects.ActivityLocation;
using ObjSpawnLocation = Game.Objects.SpawnLocation;
using ObjSubObject = Game.Objects.SubObject;
using ObjTransform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLodgeSpotDiag : GameSystemBase
    {
        /// <summary>Simulation frames between signature polls.</summary>
        internal const int PollFrames = 512;
        internal const int MaxChangeLines = 12;
        internal const int MaxSpotLinesPerLodge = 48;
        internal const int MaxWalkDepth = 3;
        internal const int MaxWalkObjects = 256;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        private PrefabSystem m_PrefabSystem;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private EntityQuery m_BuildingQuery;

        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;
        private int m_Frame, m_ChangeLines;
        private string m_Signature = string.Empty;

        /// <summary>Registered entries of one building's SpawnLocationElement buffer.</summary>
        private struct Counts
        {
            public int Spawn, Hangaround, Parking, Seats, Linked, Stale;
            public bool HasBuffer;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });
            Mod.Log.Info($"{nameof(SkiLodgeSpotDiag)} created (read-only: the spawn spots the engine registered per lodge)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Frame = 0;
            m_ChangeLines = 0;
            m_Signature = string.Empty;
            if (!m_Armed)
                return;
            try
            {
                string line = SummaryLine(out string signature);
                m_Signature = signature;
                Mod.Log.Info("Lodge [spots]: load - " + line);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiLodgeSpotDiag), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            if (++m_Frame % PollFrames != 0 || !SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return;
            try
            {
                string line = SummaryLine(out string signature);
                if (signature == m_Signature)
                    return;
                m_Signature = signature;
                if (m_ChangeLines >= MaxChangeLines)
                    return;
                m_ChangeLines++;
                Mod.Log.Info("Lodge [spots]: changed - " + line + (m_ChangeLines == MaxChangeLines ? " (last change line this load; the DUMP still prints)" : string.Empty));
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiLodgeSpotDiag), " - lodge spot diagnostics disabled until the next game load (diagnostic only, nothing " +
                                                   "else is affected). Please report this stack", e);
        }


        private void CollectBuildings(List<Entity> lodges, List<Entity> signs)
        {
            HashSet<Entity> lodgePrefabs = m_PrefabCatalog.LodgePrefabSet;
            using (var entities = m_BuildingQuery.ToEntityArray(Allocator.Temp))
            using (var prefabRefs = m_BuildingQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity prefab = prefabRefs[i].m_Prefab;
                    if (prefab == Entity.Null)
                        continue;
                    if (lodgePrefabs.Contains(prefab))
                        lodges.Add(entities[i]);
                    else if (m_PrefabCatalog.IsSign(prefab))
                        signs.Add(entities[i]);
                }
            }
            // By Index: the query order follows the chunks, which reorder without any count change (a false "changed" line)
            lodges.Sort((x, y) => x.Index != y.Index ? x.Index.CompareTo(y.Index) : x.Version.CompareTo(y.Version));
            signs.Sort((x, y) => x.Index != y.Index ? x.Index.CompareTo(y.Index) : x.Version.CompareTo(y.Version));
        }

        /// <summary>The registered entries of the building's buffer by type (the engine's own list).</summary>
        private Counts CountSpots(Entity building)
        {
            var c = new Counts();
            if (!EntityManager.TryGetBuffer(building, isReadOnly: true, out DynamicBuffer<SpawnLocationElement> buffer))
                return c;
            c.HasBuffer = true;
            for (int i = 0; i < buffer.Length; i++)
            {
                SpawnLocationElement el = buffer[i];
                if (!EntityManager.Exists(el.m_SpawnLocation))
                {
                    c.Stale++;
                    continue;
                }
                switch (el.m_Type)
                {
                    case SpawnLocationType.SpawnLocation:
                        c.Spawn++;
                        if (EntityManager.HasComponent<ObjActivityLocation>(el.m_SpawnLocation))
                            c.Seats++;
                        if (EntityManager.TryGetComponent(el.m_SpawnLocation, out ObjSpawnLocation sl) && sl.m_ConnectedLane1 != Entity.Null)
                            c.Linked++;
                        break;
                    case SpawnLocationType.HangaroundLocation:
                        c.Hangaround++;
                        break;
                    case SpawnLocationType.ParkingLane:
                        c.Parking++;
                        break;
                }
            }
            return c;
        }

        /// <summary>The one-line summary and a signature that changes when any lodge's or sign's registered counts do.</summary>
        private string SummaryLine(out string signature)
        {
            var lodges = new List<Entity>(8);
            var signs = new List<Entity>(4);
            CollectBuildings(lodges, signs);
            var sb = new StringBuilder(256);
            var sig = new StringBuilder(128);
            sb.Append(lodges.Count).Append(" lodge(s)");
            for (int i = 0; i < lodges.Count; i++)
            {
                Entity lodge = lodges[i];
                Counts c = CountSpots(lodge);
                sb.Append("; ").Append(PrefabNameOf(lodge)).Append(' ').Append(SkiLog.Ent(lodge)).Append(": ");
                AppendCounts(sb, c);
                sig.Append(lodge.Index).Append(':').Append(lodge.Version).Append(':').Append(c.Spawn).Append('/').Append(c.Hangaround)
                   .Append('/').Append(c.Parking).Append('/').Append(c.Seats).Append('/').Append(c.Linked).Append('|');
            }
            for (int i = 0; i < signs.Count; i++)
            {
                Counts c = CountSpots(signs[i]);
                sb.Append("; sign ").Append(SkiLog.Ent(signs[i])).Append(" holds ");
                AppendCounts(sb, c);
                sig.Append('s').Append(signs[i].Index).Append(':').Append(c.Spawn).Append('/').Append(c.Hangaround).Append('/')
                   .Append(c.Parking).Append('|');
            }
            signature = sig.ToString();
            return sb.ToString();
        }

        private static void AppendCounts(StringBuilder sb, Counts c)
        {
            if (!c.HasBuffer)
            {
                sb.Append("no SpawnLocationElement buffer");
                return;
            }
            sb.Append(c.Spawn).Append(" spawn (").Append(c.Seats).Append(" seat(s), ").Append(c.Linked).Append(" linked to a lane), ")
              .Append(c.Hangaround).Append(" hangaround, ").Append(c.Parking).Append(" parking");
            if (c.Stale > 0)
                sb.Append(", ").Append(c.Stale).Append(" stale");
        }


        /// <summary>On demand (hub dev-tab DUMP). Main thread, never throws.</summary>
        internal void DumpAll(string reason)
        {
            if (!m_Armed)
            {
                Mod.Log.Info($"Lodge [spots]: DUMP ({reason}) - not armed (no game loaded)");
                return;
            }
            try
            {
                var lodges = new List<Entity>(8);
                var signs = new List<Entity>(4);
                CollectBuildings(lodges, signs);
                var sb = new StringBuilder(1024);
                sb.Append("Lodge [spots]: DUMP (").Append(reason).Append(") - ").Append(lodges.Count).Append(" lodge(s), ")
                  .Append(signs.Count).Append(" sign(s); ").Append(m_ChangeLines).Append(" change line(s) this load")
                  .Append(m_Disabled ? "; poll DISABLED after an exception" : string.Empty);
                for (int i = 0; i < lodges.Count; i++)
                {
                    sb.Append('\n');
                    DumpLodge(sb, lodges[i]);
                }
                for (int i = 0; i < signs.Count; i++)
                {
                    Counts c = CountSpots(signs[i]);
                    sb.Append("\n  sign ").Append(SkiLog.Ent(signs[i])).Append(": ");
                    AppendCounts(sb, c);
                    sb.Append(" (every owned upgrade's spots are copied up the owner chain, ReferencesSystem.cs:51-117)");
                }
                Mod.Log.Info(sb.ToString());
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Lodge [spots]: DUMP ({reason}) failed ({e.GetType().Name}: {e.Message}) - non-fatal");
            }
        }

        private void DumpLodge(StringBuilder sb, Entity lodge)
        {
            Counts c = CountSpots(lodge);
            bool hasT = EntityManager.TryGetComponent(lodge, out ObjTransform lodgeT);
            Entity sign = EntityManager.TryGetComponent(lodge, out Owner owner) ? owner.m_Owner : Entity.Null;
            if (sign == Entity.Null)
                m_Attractiveness.TryGetTopLevelLink(lodge, out sign);   // published top-level link (Null = not linked)
            sb.Append("  lodge ").Append(SkiLog.Ent(lodge)).Append(" '").Append(PrefabNameOf(lodge)).Append("' (sign ").Append(SkiLog.Ent(sign)).Append(") at ")
              .Append(hasT ? Fmt(lodgeT.m_Position) : "?").Append(": registered ");
            AppendCounts(sb, c);

            var registered = new HashSet<Entity>();
            var lines = new List<string>(32);
            int extra = 0;

            // 1) every entry of the engine's buffer
            if (EntityManager.TryGetBuffer(lodge, isReadOnly: true, out DynamicBuffer<SpawnLocationElement> buffer))
            {
                var elements = new List<SpawnLocationElement>(buffer.Length);
                for (int i = 0; i < buffer.Length; i++)
                    elements.Add(buffer[i]);
                for (int i = 0; i < elements.Count; i++)
                {
                    Entity e = elements[i].m_SpawnLocation;
                    registered.Add(e);
                    AddLine(lines, ref extra, DescribeRegistered(e, elements[i].m_Type, lodge, hasT, lodgeT));
                }
            }

            // 2) spot-bearing sub-objects the walk finds that the buffer does not hold, and the access markers (never in it)
            int scanned = 0;
            var seen = new HashSet<Entity>();
            WalkObjects(lodge, lodge, hasT, lodgeT, 1, registered, seen, lines, ref extra, ref scanned);

            // 3) sub-areas not registered (a walking area, or a hangaround area the buffer lacks)
            if (EntityManager.TryGetBuffer(lodge, isReadOnly: true, out DynamicBuffer<Game.Areas.SubArea> subAreas))
            {
                var areas = new List<Entity>(subAreas.Length);
                for (int i = 0; i < subAreas.Length; i++)
                    areas.Add(subAreas[i].m_Area);
                sb.Append("; sub-areas ").Append(areas.Count);
                for (int i = 0; i < areas.Count; i++)
                {
                    if (registered.Contains(areas[i]))
                        continue;
                    AddLine(lines, ref extra, DescribeArea(areas[i], false, hasT, lodgeT));
                }
            }
            sb.Append("; sub-objects scanned ").Append(scanned).Append(scanned >= MaxWalkObjects ? " (cap)" : string.Empty);
            for (int i = 0; i < lines.Count; i++)
                sb.Append("\n    ").Append(lines[i]);
            if (extra > 0)
                sb.Append("\n    ... ").Append(extra).Append(" more spot line(s) not printed (cap ").Append(MaxSpotLinesPerLodge).Append(" per lodge)");
        }

        private void AddLine(List<string> lines, ref int extra, string line)
        {
            if (lines.Count >= MaxSpotLinesPerLodge)
                extra++;
            else
                lines.Add(line);
        }

        private string DescribeRegistered(Entity e, SpawnLocationType type, Entity lodge, bool hasT, ObjTransform lodgeT)
        {
            if (!EntityManager.Exists(e))
                return "registered " + type + " " + SkiLog.Ent(e) + ": STALE (entity gone)";
            if (type == SpawnLocationType.HangaroundLocation)
                return DescribeArea(e, true, hasT, lodgeT);
            if (type == SpawnLocationType.ParkingLane)
                return "parking lane " + SkiLog.Ent(e) + " '" + PrefabNameOf(e) + "': registered yes";
            return DescribeSpawn(e, true, lodge, hasT, lodgeT);
        }

        private string DescribeSpawn(Entity e, bool isRegistered, Entity lodge, bool hasT, ObjTransform lodgeT)
        {
            var sb = new StringBuilder(160);
            bool seat = EntityManager.HasComponent<ObjActivityLocation>(e);
            sb.Append(seat ? "seat " : "spawn ").Append(SkiLog.Ent(e)).Append(" '").Append(PrefabNameOf(e)).Append("' at ")
              .Append(LocalOf(e, hasT, lodgeT)).Append(" depth ").Append(OwnerDepth(e, lodge));
            Entity prefab = EntityManager.TryGetComponent(e, out PrefabRef pr) ? pr.m_Prefab : Entity.Null;
            if (prefab != Entity.Null && EntityManager.TryGetComponent(prefab, out SpawnLocationData d))
            {
                sb.Append(": ").Append(d.m_ConnectionType).Append(", activity ").Append(MaskText(d.m_ActivityMask.m_Mask));
                if (d.m_HangaroundOnLane)
                    sb.Append(", hangaround-on-lane");
                if (d.m_RequireAuthorization)
                    sb.Append(", restricted");
            }
            else
                sb.Append(": no SpawnLocationData on the prefab");
            if (EntityManager.TryGetComponent(e, out ObjSpawnLocation sl))
            {
                sb.Append("; group ").Append(sl.m_GroupIndex).Append(", flags ").Append(sl.m_Flags)
                  .Append(", lane1 ").Append(sl.m_ConnectedLane1 != Entity.Null ? "linked" : "none")
                  .Append(", lane2 ").Append(sl.m_ConnectedLane2 != Entity.Null ? "linked" : "none");
            }
            sb.Append("; registered ").Append(isRegistered ? "yes" : "NO");
            return sb.ToString();
        }

        private string DescribeArea(Entity area, bool isRegistered, bool hasT, ObjTransform lodgeT)
        {
            var sb = new StringBuilder(160);
            bool hang = EntityManager.HasComponent<Game.Areas.HangaroundLocation>(area);
            sb.Append(hang ? "hangaround area " : "area ").Append(SkiLog.Ent(area)).Append(" '").Append(PrefabNameOf(area)).Append('\'');
            if (EntityManager.TryGetComponent(area, out Game.Areas.Geometry g))
                sb.Append(" center ").Append(hasT ? Fmt(ToLocal(g.m_CenterPosition, lodgeT)) : Fmt(g.m_CenterPosition)).Append(", surface ")
                  .Append(g.m_SurfaceArea.ToString("F0", Ic)).Append(" m2");
            if (EntityManager.TryGetBuffer(area, isReadOnly: true, out DynamicBuffer<Game.Areas.Node> nodes))
                sb.Append(", ").Append(nodes.Length).Append(" node(s)");
            Entity prefab = EntityManager.TryGetComponent(area, out PrefabRef pr) ? pr.m_Prefab : Entity.Null;
            if (prefab != Entity.Null && EntityManager.TryGetComponent(prefab, out SpawnLocationData d))
                sb.Append(", ").Append(d.m_ConnectionType).Append(", activity ").Append(MaskText(d.m_ActivityMask.m_Mask));
            if (EntityManager.TryGetBuffer(area, isReadOnly: true, out DynamicBuffer<Game.Net.SubLane> lanes))
            {
                int ped = 0, total = lanes.Length;
                for (int i = 0; i < total; i++)
                {
                    if (EntityManager.TryGetComponent(lanes[i].m_SubLane, out Game.Net.ConnectionLane cl) &&
                        (cl.m_Flags & Game.Net.ConnectionLaneFlags.Pedestrian) != 0)
                        ped++;
                }
                sb.Append("; lanes ").Append(total).Append(" (").Append(ped).Append(" pedestrian connection)");
            }
            else
                sb.Append("; no lanes");
            sb.Append("; registered ").Append(isRegistered ? "yes" : (hang ? "NO" : "n/a (not a spawn type)"));
            return sb.ToString();
        }

        private void WalkObjects(Entity owner, Entity lodge, bool hasT, ObjTransform lodgeT, int depth, HashSet<Entity> registered,
                                 HashSet<Entity> seen, List<string> lines, ref int extra, ref int scanned)
        {
            if (depth > MaxWalkDepth || !EntityManager.TryGetBuffer(owner, isReadOnly: true, out DynamicBuffer<ObjSubObject> subs))
                return;
            var children = new List<Entity>(subs.Length);
            for (int i = 0; i < subs.Length; i++)
                children.Add(subs[i].m_SubObject);
            for (int i = 0; i < children.Count; i++)
            {
                Entity e = children[i];
                if (scanned >= MaxWalkObjects)
                    return;
                if (!EntityManager.Exists(e) || !seen.Add(e))
                    continue;
                scanned++;
                if (EntityManager.HasComponent<ObjSpawnLocation>(e) && !registered.Contains(e))
                    AddLine(lines, ref extra, DescribeSpawn(e, false, lodge, hasT, lodgeT));
                else if (EntityManager.TryGetComponent(e, out Game.Routes.TakeoffLocation take))
                {
                    AddLine(lines, ref extra, "access marker " + SkiLog.Ent(e) + " '" + PrefabNameOf(e) + "' at " + LocalOf(e, hasT, lodgeT) +
                                              " depth " + OwnerDepth(e, lodge) + ": TakeoffLocation flags " + take.m_Flags +
                                              " (not a spawn spot: never in the buffer)");
                }
                WalkObjects(e, lodge, hasT, lodgeT, depth + 1, registered, seen, lines, ref extra, ref scanned);
            }
        }


        private string LocalOf(Entity e, bool hasT, ObjTransform lodgeT)
        {
            if (!EntityManager.TryGetComponent(e, out ObjTransform t))
                return "?";
            return hasT ? Fmt(ToLocal(t.m_Position, lodgeT)) : Fmt(t.m_Position);
        }

        private static float3 ToLocal(float3 world, ObjTransform lodgeT)
        {
            return math.mul(math.inverse(lodgeT.m_Rotation), world - lodgeT.m_Position);
        }

        private int OwnerDepth(Entity e, Entity lodge)
        {
            int depth = 0;
            Entity cur = e;
            while (depth < 8 && EntityManager.TryGetComponent(cur, out Owner o))
            {
                depth++;
                if (o.m_Owner == lodge)
                    return depth;
                cur = o.m_Owner;
            }
            return -1;
        }

        private string PrefabNameOf(Entity e)
        {
            try
            {
                if (EntityManager.TryGetComponent(e, out PrefabRef pr) && pr.m_Prefab != Entity.Null)
                    return m_PrefabSystem.GetPrefabName(pr.m_Prefab);
            }
            catch (Exception)
            {
            }
            return "?";
        }

        private static string MaskText(uint mask)
        {
            if (mask == 0u)
                return "none (0)";
            var sb = new StringBuilder(48);
            for (int bit = 0; bit < 32; bit++)
            {
                if ((mask & (1u << bit)) == 0u)
                    continue;
                if (sb.Length > 0)
                    sb.Append('|');
                sb.Append(((ActivityType)(bit + 1)).ToString());   // ActivityMask(type): 1 << (type - 1), ActivityMask.cs
            }
            return sb.ToString();
        }

        private static string Fmt(float3 p)
        {
            return "(" + p.x.ToString("F1", Ic) + ", " + p.y.ToString("F1", Ic) + ", " + p.z.ToString("F1", Ic) + ")";
        }

    }
}
