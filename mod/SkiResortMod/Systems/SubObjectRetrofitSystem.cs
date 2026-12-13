// SubObjectRetrofitSystem - our buildings get the prefab rows added after they were built.
// A building keeps the sub-objects it was built with: the game reconciles them with the prefab rows only when the owner is Updated or a
// SubObjectsUpdated event names it (SubObjectSystem.cs:406-417, 1.7.0f1). So the gondola base's back roof light (a RoofLightRandom01
// row at (-5, 2.8, 14.98)) never reached a station built before it: the old stations stood dark at night but for the door light.
// Once per load, each of our buildings (every lift station of the census, every top-level resort building whose prefab is ours,
// SeasonDressRules.IsOwnPrefab: a vanilla hotel linked to the resort is left as the game built it) is compared with its prefab's rows
// (SeasonDressRules.MissingRows): a row the game always places on that building (no requirement, no row Require* flag, and for a
// placeholder a variant it can place there: trash bins only with a GarbageProducer, SkiSyncCatalog.VariantPlaceable) that has no
// sub-object of its prefab, or of a variant of it, at its place in plan. A variant placed by a direct row (the school's WallLight03 next
// to its WallLight placeholder rows) answers the direct row. A carrier row (the tram base's cabins and carriages, which TramShuttleSystem
// moves along the rope) matches by prefab, not place (SeasonDressRules.IsMoverPrefab). A building that lacks one gets ONE SubObjectsUpdated event (the vanilla idiom of WetnessSystem.cs:91-95). The game then
// rebuilds that building's sub-objects from its rows: the existing ones are reused by prefab (SubObjectSystem.cs:1239-1244, :3463-3473),
// the missing ones are created. No Transform written, nothing deleted or created by this system but the event entity, which the game's
// event cleanup removes at the frame end. Idempotent: the next load finds the rows and asks nothing.
// Scheduling (load-bearing): UpdateAt<SubObjectRetrofitSystem>(Modification1). The event must stand before SubObjectSystem
// (Modification2B) of the same frame. Game mode only. The building lists fill once the census and the attraction recompute ran, so the
// pass repeats every CheckEveryFrames and looks at each building once per load.
// Logs: one ARMED line per load, one [rows] line per pass that asked for a rebuild (building, prefab, missing rows by prefab), a summary
// line when a pass saw new buildings, a one-shot "!!!" catch that turns the system off until the next load. Both [rows] lines carry the
// load's totals. A load stops the passes at its preload (OnGamePreload) until its OnGameLoadingComplete: the game updates the
// modification phase while it loads, and a pass there would run on the old load's state and counters (its [rows] line would come
// before the load's ARMED line and outside its "this load" count).

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SubObjectRetrofitSystem : GameSystemBase
    {
        private const string Tag = "Retrofit";
        private const int CheckEveryFrames = 256;
        /// <summary>Rebuild lines written per pass at most (the rest are counted in the pass line).</summary>
        private const int LinesPerPass = 6;
        // Game.Prefabs.SubObjectFlags Require* bits (SubObjectFlags.cs, 1.7.0f1): a row placed only on a condition (SkiSyncSystem.RequireMask)
        private const int RequireMask = 0x10 | 0x20 | 0x40 | 0x80;

        private LiftCensusSystem m_Census;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private PrefabSystem m_Prefabs;
        private EntityArchetype m_EventArchetype;

        private bool m_Game, m_Armed, m_Failed;
        private int m_Frame, m_Looked, m_Asked;
        private readonly HashSet<Entity> m_Checked = new HashSet<Entity>();
        private readonly List<Entity> m_Candidates = new List<Entity>(), m_Signs = new List<Entity>();
        private readonly List<LiftCensus.Row> m_Rows = new List<LiftCensus.Row>();
        private readonly Dictionary<Entity, PrefabRows> m_RowsOf = new Dictionary<Entity, PrefabRows>();
        private readonly List<SeasonDressRules.Have> m_Have = new List<SeasonDressRules.Have>();
        private readonly List<int> m_Missing = new List<int>();

        /// <summary>A building prefab's rows as the rule reads them, and its variants mapped to their placeholder row prefab.</summary>
        private sealed class PrefabRows
        {
            public readonly List<SeasonDressRules.Row> Rows = new List<SeasonDressRules.Row>();
            public readonly List<Entity> RowPrefab = new List<Entity>();
            public readonly Dictionary<Entity, Entity> KeyOf = new Dictionary<Entity, Entity>();
            public int Always;
            public bool Own;
        }

        /// <summary>Buildings looked at and rebuilds asked this load (dev / bridge).</summary>
        public int LookedThisLoad => m_Looked;
        public int AskedThisLoad => m_Asked;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_EventArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<SubObjectsUpdated>());
        }

        /// <summary>A load begins: no pass until it completes (the game runs the modification phase while it loads).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Game = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Armed = m_Failed = false;
            m_Frame = m_Looked = m_Asked = 0;
            m_Checked.Clear();
            m_RowsOf.Clear();
        }

        protected override void OnUpdate()
        {
            if (!m_Game || m_Failed)
                return;
            try
            {
                if (++m_Frame < CheckEveryFrames)
                    return;
                m_Frame = 0;
                if (!m_Armed)
                {
                    m_Armed = true;
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (once per load, each lift station and resort building whose prefab gained a row since it " +
                                 "was built gets one sub-object rebuild; every " + CheckEveryFrames + " frames until each building was looked at)");
                }
                Pass();
            }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error($"!!! {nameof(SubObjectRetrofitSystem)} EXCEPTION: the row retrofit is off until the next load (old buildings keep " +
                              $"their sub-objects as built). Please report this stack:\n{e}");
            }
        }

        private void Pass()
        {
            m_Candidates.Clear();
            m_Census.CopyRows(m_Rows);
            foreach (LiftCensus.Row r in m_Rows)
            {
                if (!r.Base.IsNull)
                    m_Candidates.Add(LiftCensusSystem.Ent(r.Base));
                if (!r.Top.IsNull)
                    m_Candidates.Add(LiftCensusSystem.Ent(r.Top));
            }
            var tops = new List<Entity>();
            m_Attractiveness.CopyTopLevelLinks(tops, m_Signs);
            m_Candidates.AddRange(tops);

            int looked = 0, asked = 0, lines = 0, others = 0;
            StringBuilder text = null;
            foreach (Entity b in m_Candidates)
            {
                if (b == Entity.Null || m_Checked.Contains(b) || !EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) ||
                    EntityManager.HasComponent<Temp>(b))
                    continue;
                m_Checked.Add(b);
                looked++;
                if (!EntityManager.TryGetComponent(b, out PrefabRef pr) || !EntityManager.TryGetComponent(b, out Transform at))
                    continue;
                PrefabRows rows = RowsOf(pr.m_Prefab);
                if (!rows.Own)
                {
                    others++;
                    continue;
                }
                if (rows.Always == 0)
                    continue;
                bool garbage = EntityManager.HasComponent<Game.Buildings.GarbageProducer>(b);
                m_Have.Clear();
                if (EntityManager.TryGetBuffer(b, true, out DynamicBuffer<SubObject> subs))
                {
                    for (int i = 0; i < subs.Length; i++)
                    {
                        Entity s = subs[i].m_SubObject;
                        if (!EntityManager.TryGetComponent(s, out PrefabRef sp) || EntityManager.HasComponent<Deleted>(s) ||
                            !EntityManager.TryGetComponent(s, out Transform st))
                            continue;
                        int alt = rows.KeyOf.TryGetValue(sp.m_Prefab, out Entity k) ? k.Index : SeasonDressRules.NoKey;
                        m_Have.Add(new SeasonDressRules.Have
                        {
                            Key = sp.m_Prefab.Index, Alt = alt, Xz = SeasonDressRules.LocalXz(st.m_Position, at.m_Position, at.m_Rotation),
                        });
                    }
                }
                m_Missing.Clear();
                int missing = SeasonDressRules.MissingRows(rows.Rows, m_Have, m_Missing, garbage);
                if (missing == 0)
                    continue;
                AskRebuild(b);
                asked++;
                if (lines++ < LinesPerPass)
                {
                    text ??= new StringBuilder();
                    text.Append(text.Length > 0 ? "; " : string.Empty).Append(NameOf(pr.m_Prefab)).Append(' ').Append(SkiLog.Ent(b))
                        .Append(": ").Append(missing).Append(" row(s) missing (");
                    for (int i = 0; i < m_Missing.Count && i < 3; i++)
                        text.Append(i > 0 ? ", " : string.Empty).Append(NameOf(rows.RowPrefab[m_Missing[i]]))
                            .Append(" at (").Append(rows.Rows[m_Missing[i]].Xz.x.ToString("F1")).Append(", ")
                            .Append(rows.Rows[m_Missing[i]].Xz.y.ToString("F1")).Append(')');
                    text.Append(m_Missing.Count > 3 ? ", ...)" : ")");
                }
            }
            m_Looked += looked;
            m_Asked += asked;
            if (asked > 0)
                Mod.Log.Info($"{Tag} [rows]: {asked} of {looked} building(s) lack a prefab row they were built before; the game rebuilds their " +
                             $"sub-objects once: {text}" + (asked > LinesPerPass ? $"; {asked - LinesPerPass} more" : string.Empty) +
                             $" ({m_Looked} this load, {m_Asked} rebuilt)");
            else if (looked > 0)
                Mod.Log.Info($"{Tag} [rows]: {looked} building(s) looked at, every prefab row in place ({m_Looked} this load, {m_Asked} rebuilt" +
                             (others > 0 ? $"; {others} not ours, left as the game built them)" : ")"));
        }

        /// <summary>The rows of a building prefab, once per prefab per load.</summary>
        private PrefabRows RowsOf(Entity prefab)
        {
            if (m_RowsOf.TryGetValue(prefab, out PrefabRows rows))
                return rows;
            rows = new PrefabRows();
            m_RowsOf[prefab] = rows;
            rows.Own = m_Prefabs.TryGetPrefab(prefab, out PrefabBase pb) && pb != null && SeasonDressRules.IsOwnPrefab(pb.name);
            if (!rows.Own || !EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<Game.Prefabs.SubObject> buf))
                return rows;
            for (int i = 0; i < buf.Length; i++)
            {
                Game.Prefabs.SubObject so = buf[i];
                Entity p = so.m_Prefab;
                bool conditional = ((int)so.m_Flags & RequireMask) != 0;   // elevated, outside connection, dead end, orphan: a net's condition
                SeasonDressRules.RowGate gate = SeasonDressRules.RowGate.Any;
                if (EntityManager.TryGetComponent(p, out PlaceholderObjectData ph))
                {
                    conditional |= ph.m_RequirementMask != 0;   // weather, wealth, renters (the flags of every variant, ORed)
                    bool anyFree = false, anyGarbage = false;
                    if (EntityManager.TryGetBuffer(p, true, out DynamicBuffer<PlaceholderObjectElement> variants))
                        for (int v = 0; v < variants.Length; v++)
                        {
                            Entity variant = variants[v].m_Object;
                            if (variant == Entity.Null)
                                continue;
                            if (!rows.KeyOf.ContainsKey(variant))
                                rows.KeyOf[variant] = p;
                            // a theme or DLC requirement (m_Requirement) is not in the mask
                            if (EntityManager.TryGetBuffer(variant, true, out DynamicBuffer<ObjectRequirementElement> vr) && vr.Length > 0)
                            {
                                conditional = true;
                                continue;
                            }
                            // a fill-level prop: placed only when the owner supplies what it shows (SkiSyncCatalog.VariantPlaceable)
                            bool quantity = EntityManager.TryGetComponent(variant, out QuantityObjectData q);
                            bool noRes = q.m_Resources == Game.Economy.Resource.NoResource, garbageOnly = q.m_Resources == Game.Economy.Resource.Garbage;
                            bool noFeature = q.m_MapFeature == Game.Areas.MapFeature.None;
                            if (SkiSyncCatalog.VariantPlaceable(quantity, noRes, garbageOnly, noFeature, false))
                                anyFree = true;
                            else if (SkiSyncCatalog.VariantPlaceable(quantity, noRes, garbageOnly, noFeature, true))
                                anyGarbage = true;
                        }
                    gate = SeasonDressRules.GateOf(anyFree, anyGarbage);
                }
                else if (EntityManager.TryGetBuffer(p, true, out DynamicBuffer<ObjectRequirementElement> req) && req.Length > 0)
                {
                    conditional = true;
                }
                var row = new SeasonDressRules.Row
                {
                    Key = p.Index,
                    Xz = so.m_Position.xz,
                    Probability = so.m_Probability,
                    Group = so.m_GroupIndex,
                    Parent = so.m_ParentIndex,
                    Conditional = conditional,
                    Placement = (so.m_Flags & (SubObjectFlags.EdgePlacement | SubObjectFlags.CoursePlacement)) != 0,
                    Gate = gate,
                    Mover = m_Prefabs.TryGetPrefab(p, out PrefabBase rp) && rp != null && SeasonDressRules.IsMoverPrefab(rp.name),
                };
                rows.Rows.Add(row);
                rows.RowPrefab.Add(p);
                if (SeasonDressRules.AlwaysSpawns(row, true))   // the building's garbage decides per building
                    rows.Always++;
            }
            return rows;
        }

        private string NameOf(Entity prefab)
        {
            return m_Prefabs.TryGetPrefab(prefab, out PrefabBase pb) && pb != null ? pb.name : SkiLog.Ent(prefab);
        }

        /// <summary>One SubObjectsUpdated event naming <paramref name="building"/> (WetnessSystem.cs:91-95's idiom): the game rebuilds its
        /// sub-objects from the prefab rows at SubObjectSystem (Modification2B) of this frame; the event cleanup removes the entity.</summary>
        private void AskRebuild(Entity building)
        {
            using (var created = new Unity.Collections.NativeArray<Entity>(1, Unity.Collections.Allocator.Temp))
            {
                EntityManager.CreateEntity(m_EventArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                EntityManager.SetComponentData(created[0], new SubObjectsUpdated(building));
            }
        }
    }
}
