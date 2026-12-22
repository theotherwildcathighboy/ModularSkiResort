// Numbers the lifts per ski area (LiftNumberRule), saved in SkiLiftNumber on both stations. The one reader is SkiResortStatsSystem: the hub,
// the station signs, the trail map, the alerts and the logs read the names in its lift rows. NumbersNow computes inside a stats rebuild and
// writes nothing; only OnUpdate writes. The rows resolve to an area exactly as the stats rows do. Game mode only.
// Phase Modification4B after LiftCensusSystem: this frame's rows, paused too, so an old save is numbered before the player can build. The
// phase must stay Modification4B or the anchor is skipped.
// Logs: "created", ARMED once per load, one "LiftNumber [assign]" per number given or changed, "!!!" once on a throw. DUMP: the numbers.
// Engine notes: EngineNotes/LiftNumberSystem.md

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftNumberSystem : GameSystemBase
    {
        internal const int PollFrames = 256;
        internal const int SignPollFrames = 16;

        private LiftCensusSystem m_Census;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        // The read-only lookup idiom: stations, nodes and signs move by tools on the main thread only
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Game.Net.Edge> m_EdgeRO;
        private ComponentLookup<Game.Net.Node> m_NodeRO;

        private bool m_Armed, m_Disabled, m_WriteDue;
        private ErrorLatch m_Error;
        private int m_Frame, m_SigCensus = int.MinValue, m_Passes, m_Assigned;
        private uint m_SigSigns;

        private readonly SkiResortIndex m_Index = new SkiResortIndex();
        private readonly List<Entity> m_Signs = new List<Entity>(4);
        private readonly List<float2> m_SignXz = new List<float2>(4);
        private readonly List<LiftCensus.Row> m_Rows = new List<LiftCensus.Row>(8);
        private readonly List<LiftNumberRule.Entry> m_RowEntries = new List<LiftNumberRule.Entry>(8);   // per census row
        private readonly List<LiftNumberRule.Entry> m_Entries = new List<LiftNumberRule.Entry>(8);      // a lone pair is one entry
        private readonly List<int> m_EntryOfRow = new List<int>(8);
        private readonly List<HubRules.LoneStationRow> m_LoneIn = new List<HubRules.LoneStationRow>(8);
        private readonly List<int> m_LoneTop = new List<int>(8);
        private readonly List<LiftNumberRule.Write> m_Writes = new List<LiftNumberRule.Write>(4);
        private readonly List<int> m_Numbers = new List<int>(8);
        private readonly Dictionary<EntityRef, int> m_BaseUse = new Dictionary<EntityRef, int>(), m_TopUse = new Dictionary<EntityRef, int>();

        /// <summary>The number of every census row now, in row order (LiftCensusSystem.CopyRows), into <paramref name="into"/> (cleared
        /// first). A lone base and a lone top that the hub shows as one lift have one number. False (nothing copied) when the system is off:
        /// the caller ranks by height then. Main thread. Writes no component.</summary>
        internal bool NumbersNow(List<int> into)
        {
            into.Clear();
            if (!m_Armed || m_Disabled)
                return false;
            try
            {
                Compute();
                m_WriteDue |= m_Writes.Count > 0;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
            for (int k = 0; k < m_EntryOfRow.Count; k++)
                into.Add(m_Numbers[m_EntryOfRow[k]]);
            return true;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_EdgeRO = GetComponentLookup<Game.Net.Edge>(isReadOnly: true);
            m_NodeRO = GetComponentLookup<Game.Net.Node>(isReadOnly: true);
            Mod.Log.Info($"{nameof(LiftNumberSystem)} created (lifts numbered per ski area, persisted on both stations)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_WriteDue = false;
            m_Frame = m_Passes = m_Assigned = 0;
            m_SigCensus = int.MinValue;
            m_SigSigns = 0;
            m_Entries.Clear();
            m_Numbers.Clear();
            if (m_Armed)
                SkiLog.Armed("LiftNumber", "LiftNumber: ARMED — per ski area, a lift keeps its number while it exists, also when a station is built again; " +
                             "a new lift takes the lowest free number; lifts without a saved number seen together are numbered highest top first " +
                             $"(pass on a census change, signs polled every {SignPollFrames} frames, backstop every {PollFrames} frames)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftNumberSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            // No write before the signs can be read: a lift would look unlinked
            if (!m_Armed || m_Disabled || !m_Census.IsArmed || !m_Ownership.PrefabSetsReady)
                return;
            m_Frame++;
            try
            {
                bool due = m_WriteDue || m_Census.Revision != m_SigCensus || m_Frame % PollFrames == 0;
                if (!due && m_Frame % SignPollFrames == 0)
                    due = SignSignature() != m_SigSigns;
                if (!due)
                    return;
                m_SigCensus = m_Census.Revision;
                m_SigSigns = SignSignature();
                m_WriteDue = false;
                m_Passes++;
                Compute();
                for (int w = 0; w < m_Writes.Count; w++)
                    Apply(m_Writes[w]);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(LiftNumberSystem), " - lift numbers follow the station heights until the next game load. Please report this stack", e);
        }

        private uint SignSignature()
        {
            m_Ownership.CopyGates(m_Signs, m_SignXz);
            uint h = math.asuint(SkiRunOwnershipSystem.TetherMeters) + 1u;
            for (int i = 0; i < m_Signs.Count; i++)
                h = h * 16777619u ^ math.hash(new uint4((uint)m_Signs[i].Index, (uint)m_Signs[i].Version, math.asuint(m_SignXz[i].x), math.asuint(m_SignXz[i].y)));
            return h;
        }

        /// <summary>m_EntryOfRow, m_Numbers and m_Writes from the census rows, the signs and the held numbers now.</summary>
        private void Compute()
        {
            m_TransformRO.Update(this);
            m_PrefabRO.Update(this);
            m_EdgeRO.Update(this);
            m_NodeRO.Update(this);
            m_Index.Clear();
            m_Ownership.CopyGates(m_Signs, m_SignXz);
            for (int i = 0; i < m_Signs.Count; i++)
            {
                if (StatsWarmRules.SignInIndex(m_SignXz[i].x, m_SignXz[i].y))   // SkiResortStatsSystem.BuildIndexScoped's rule
                    m_Index.Add(LiftCensusSystem.Ref(m_Signs[i]), m_SignXz[i]);
            }

            m_Census.CopyRows(m_Rows);
            m_BaseUse.Clear();
            m_TopUse.Clear();
            for (int k = 0; k < m_Rows.Count; k++)
            {
                Count(m_BaseUse, m_Rows[k].Base);
                Count(m_TopUse, m_Rows[k].Top);
            }
            m_RowEntries.Clear();
            m_LoneIn.Clear();
            for (int k = 0; k < m_Rows.Count; k++)
            {
                LiftCensus.Row c = m_Rows[k];
                Entity b = LiftCensusSystem.Ent(c.Base), t = LiftCensusSystem.Ent(c.Top);
                float baseY = StubTip(b, out float2 baseXz), topY = StubTip(t, out float2 topXz);
                // SkiResortStatsSystem.CollectLifts' area rule: the base's place, else the top's, else the line's start
                float2 at = SkiMath.IsFinite(baseY) ? baseXz : SkiMath.IsFinite(topY) ? topXz : EdgeStart(LiftCensusSystem.Ent(c.Id));
                if (!m_Index.TryResolve(at, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _))
                    sign = EntityRef.Null;
                bool hasBase = IsLive(b), hasTop = IsLive(t);
                m_RowEntries.Add(new LiftNumberRule.Entry
                {
                    Id = c.Id,
                    Sign = sign,
                    Base = hasBase ? c.Base : EntityRef.Null,
                    Top = hasTop ? c.Top : EntityRef.Null,
                    BaseShared = hasBase && m_BaseUse[c.Base] > 1,
                    TopShared = hasTop && m_TopUse[c.Top] > 1,
                    Complete = c.State == LiftCensus.State.Complete,
                    TopTipY = topY,
                    BaseHold = hasBase ? HoldOf(b) : default,
                    TopHold = hasTop ? HoldOf(t) : default,
                });
                m_LoneIn.Add(new HubRules.LoneStationRow
                {
                    Area = m_Index.IndexOf(sign), State = c.State == LiftCensus.State.StationsOnly ? 4 : 0, HasBase = hasBase, HasTop = hasTop, Mixed = c.Mixed, Type = c.Type,
                });
            }

            // The hub shows a lone base and a lone top as one lift (MergeLoneStationPairs): one number, on the top's row
            HubRules.PairLoneStations(m_LoneIn, m_LoneTop);
            for (int k = 0; k < m_RowEntries.Count; k++)
            {
                int top = m_LoneTop[k];
                if (top < 0)
                    continue;
                LiftNumberRule.Entry pair = m_RowEntries[top], lone = m_RowEntries[k];
                pair.Base = lone.Base;
                pair.BaseShared = lone.BaseShared;
                pair.BaseHold = lone.BaseHold;
                m_RowEntries[top] = pair;
            }
            m_Entries.Clear();
            m_EntryOfRow.Clear();
            for (int k = 0; k < m_RowEntries.Count; k++)
            {
                m_EntryOfRow.Add(m_LoneTop[k] < 0 ? m_Entries.Count : -1);
                if (m_LoneTop[k] < 0)
                    m_Entries.Add(m_RowEntries[k]);
            }
            for (int k = 0; k < m_RowEntries.Count; k++)
            {
                if (m_LoneTop[k] >= 0)
                    m_EntryOfRow[k] = m_EntryOfRow[m_LoneTop[k]];
            }
            LiftNumberRule.Assign(m_Entries, m_Writes, m_Numbers);
        }

        private void Apply(LiftNumberRule.Write write)
        {
            Entity station = LiftCensusSystem.Ent(write.Station), sign = LiftCensusSystem.Ent(write.Sign), partner = LiftCensusSystem.Ent(write.Partner);
            bool has = EntityManager.TryGetComponent(station, out SkiLiftNumber old);
            if (has)
                EntityManager.SetComponentData(station, old.WithNumber(sign, write.Number, partner, write.Complete));
            else
                EntityManager.AddComponentData(station, new SkiLiftNumber(sign, write.Number, partner, write.Complete)); // SPARE-OK: the station has no number yet. perf-sync-ok: once per new station (an old save: once per station at its first frame)
            if (has && old.m_Number == write.Number && old.m_Sign == sign)
                return;   // only the partner or the complete bit moved
            m_Assigned++;
            Mod.Log.Info($"LiftNumber [assign] station {SkiLog.Ent(station)}: number {write.Number} in the area of Welcome Sign {SkiLog.Ent(sign)} (" +
                         (!has ? "had none" : $"had {old.m_Number}" + (old.m_Sign != sign ? $" in the area of {SkiLog.Ent(old.m_Sign)}" : "")) + ")");
        }

        private static void Count(Dictionary<EntityRef, int> use, EntityRef station)
        {
            if (!station.IsNull)
                use[station] = use.TryGetValue(station, out int n) ? n + 1 : 1;
        }

        private LiftNumberRule.Hold HoldOf(Entity station)
        {
            if (!EntityManager.TryGetComponent(station, out SkiLiftNumber n))
                return default;
            return new LiftNumberRule.Hold
            {
                Has = true, Sign = LiftCensusSystem.Ref(n.m_Sign), Partner = LiftCensusSystem.Ref(n.m_Partner), Number = n.m_Number,
                Complete = n.Complete,
            };
        }

        private bool IsLive(Entity e)
        {
            return e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);
        }

        /// <summary>SkiResortStatsSystem.StubTip: the height the hub ranked lifts by before numbers were saved. NaN without a Transform.</summary>
        private float StubTip(Entity station, out float2 xz)
        {
            xz = new float2(float.NaN, float.NaN);
            if (station == Entity.Null || !m_TransformRO.TryGetComponent(station, out Game.Objects.Transform t))
                return float.NaN;
            float stubZ = StationAlign.StubTipLocalZ;
            if (m_PrefabRO.TryGetComponent(station, out PrefabRef pr) && m_PrefabCatalog.TryGetStation(pr.m_Prefab, out StationDef def) && def != null)
                stubZ = def.StubTipLocalZ;
            xz = t.m_Position.xz;
            return StationAlign.StubTip(t.m_Position, t.m_Rotation, stubZ).y;
        }

        private float2 EdgeStart(Entity edge)
        {
            return edge != Entity.Null && m_EdgeRO.TryGetComponent(edge, out Game.Net.Edge e) && m_NodeRO.TryGetComponent(e.m_Start, out Game.Net.Node n)
                ? n.m_Position.xz
                : new float2(float.NaN, float.NaN);
        }

        /// <summary>DUMP: the counts and every number of the last pass.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  lift numbers: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled).Append(", passes ").Append(m_Passes)
              .Append(", assigned ").Append(m_Assigned).Append(';');
            if (m_Entries.Count == 0)
                sb.Append(" no lift");
            for (int i = 0; i < m_Entries.Count && i < m_Numbers.Count; i++)
            {
                LiftNumberRule.Entry e = m_Entries[i];
                sb.Append(" base ").Append(e.Base).Append(" top ").Append(e.Top).Append(" sign ").Append(e.Sign).Append(" = ").Append(m_Numbers[i])
                  .Append(" (saved ").Append(e.BaseHold.Number).Append('/').Append(e.TopHold.Number).Append(");");
            }
            sb.Append('\n');
        }
    }
}
