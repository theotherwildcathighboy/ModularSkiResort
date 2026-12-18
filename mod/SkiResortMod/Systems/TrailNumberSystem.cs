// Numbers the pistes per ski area (TrailNumberRule). The number lives in SkiTrailNumber on the trail (persisted), so
// it is the same across frames, saves and loads. The hub rows, the Plan labels, the EU blades and the picture overlays read ShownNumberOf.
// A pass runs when TrailSystem.Version moves (a trail drawn, split, joined, cut, deleted, relinked or loaded) and every PollFrames frames as a
// backstop. It writes only the trails whose number is missing, belongs to another area or clashes. An undone delete brings its number back
// (TrailSystem.Recreate), an undone split deletes the new piece. Game mode only. Phase PostTool after TrailSystem (it
// runs paused too, so the first pass after a load numbers the trails on the first frame, before any sim tick: the Plan and the poster of a
// paused fresh load show their numbers; the hub keys on Revision).
// Logs: "created", ARMED once per load, one "TrailNumber [assign]" per number given, "!!!" once on a throw. DUMP: the numbers.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailNumberSystem : GameSystemBase
    {
        internal const int PollFrames = 256;

        /// <summary>The live system (the WE formula reads it: Write Everywhere runs outside our systems). Null before the first create.</summary>
        public static TrailNumberSystem Current { get; private set; }

        private TrailSystem m_Trails;
        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;
        private int m_Frame, m_SigVersion = int.MinValue, m_Revision, m_Passes, m_Assigned;

        private readonly List<Entity> m_Ents = new List<Entity>(16);
        private readonly List<TrailNumberRule.Entry> m_Entries = new List<TrailNumberRule.Entry>(16);
        private readonly List<TrailNumberRule.Write> m_Writes = new List<TrailNumberRule.Write>(2);
        private readonly List<int> m_ShownList = new List<int>(16);
        private readonly Dictionary<Entity, int> m_Shown = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, int> m_ShownNext = new Dictionary<Entity, int>();
        private readonly Dictionary<long, Dictionary<string, string>> m_Labels = new Dictionary<long, Dictionary<string, string>>();

        /// <summary>Moves when any number changes (the hub's rows and the map key on it).</summary>
        internal int Revision => m_Revision;

        /// <summary>The trail's number (1 and up), 0 for a trail without one (a cat track, a bowl, an unlinked trail, none yet).</summary>
        public int ShownNumberOf(Entity trail)
        {
            return m_Shown.TryGetValue(trail, out int n) ? n : 0;
        }

        /// <summary>"12 Falcon Plunge" for a numbered trail, the name for any other. The strings are cached per (number, name): a Write
        /// Everywhere formula polls this and must not allocate each time.</summary>
        public string Labeled(Entity trail, string name)
        {
            int n = ShownNumberOf(trail);
            if (n < 1 || string.IsNullOrEmpty(name))
                return name;
            if (!m_Labels.TryGetValue(n, out Dictionary<string, string> byName))
                m_Labels[n] = byName = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!byName.TryGetValue(name, out string label))
            {
                if (byName.Count > 32)
                    byName.Clear();
                byName[name] = label = TrailNumberRule.Label(n, name);
            }
            return label;
        }

        /// <summary>The text of an EU blade: "12 Name" when JunctionSignRules.BladeLabel says it fits the blade's name field, else the name.
        /// Cached like Labeled.</summary>
        public string BladeLabeled(Entity trail, string name)
        {
            int n = ShownNumberOf(trail);
            if (n < 1 || string.IsNullOrEmpty(name))
                return name;
            string label = JunctionSignRules.BladeLabel(n, name);
            return ReferenceEquals(label, name) || label == name ? name : Labeled(trail, name);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            Current = this;
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            Mod.Log.Info($"{nameof(TrailNumberSystem)} created (pistes numbered per ski area, persisted on the trail)");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Frame = m_Passes = m_Assigned = 0;
            m_SigVersion = int.MinValue;
            m_Shown.Clear();
            m_Revision++;
            if (m_Armed)
                SkiLog.Armed("TrailNumber", "TrailNumber: ARMED — per ski area, a piste keeps its number while it exists and stays in that area; a new, split or " +
                             "relinked piste takes the lowest free number; trails seen together are numbered highest top first; cat tracks and " +
                             $"bowls carry none (pass on a trail change, backstop every {PollFrames} frames)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailNumberSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Frame++;
            int version = m_Trails.Version;
            if (version == m_SigVersion && m_Frame % PollFrames != 0)
                return;
            try
            {
                Pass(version);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(TrailNumberSystem), " - trail numbers frozen until the next game load. Please report this stack", e);
            }
        }

        private void Pass(int version)
        {
            m_SigVersion = version;
            m_Passes++;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            m_Ents.Clear();
            m_Entries.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry t = trails[i];
                if (!EntityManager.Exists(t.Entity))
                    continue;
                bool piste = t.Trail.m_Kind == TrailRules.TrailGroomed || t.Trail.m_Kind == TrailRules.TrailNatural;
                bool linked = piste && t.Gate != Entity.Null && m_Trails.IsBound(t.Entity);
                bool has = EntityManager.TryGetComponent(t.Entity, out SkiTrailNumber held);
                bool heldHere = has && linked && held.m_Number >= 1 && held.m_Sign == t.Gate;
                m_Ents.Add(t.Entity);
                m_Entries.Add(new TrailNumberRule.Entry
                {
                    Trail = LiftCensusSystem.Ref(t.Entity),
                    Sign = linked ? LiftCensusSystem.Ref(t.Gate) : EntityRef.Null,
                    Piste = piste,
                    Has = has,
                    HeldSign = has && held.m_Sign != Entity.Null ? LiftCensusSystem.Ref(held.m_Sign) : EntityRef.Null,
                    Number = has ? held.m_Number : 0,
                    Created = t.Trail.m_Created,
                    // The top matters only to a trail that is about to be numbered (the order of a conversion or an old save's first pass)
                    TopM = linked && !heldHere ? m_Trails.ProfileOf(t.Shape).TopM : 0f,
                });
            }
            TrailNumberRule.Assign(m_Entries, m_Writes, m_ShownList);

            for (int w = 0; w < m_Writes.Count; w++)
            {
                TrailNumberRule.Write write = m_Writes[w];
                Entity trail = LiftCensusSystem.Ent(write.Trail);
                Entity sign = LiftCensusSystem.Ent(write.Sign);
                bool has = EntityManager.TryGetComponent(trail, out SkiTrailNumber old);
                if (has)
                    EntityManager.SetComponentData(trail, old.WithNumber(sign, write.Number));
                else
                    EntityManager.AddComponentData(trail, new SkiTrailNumber(sign, write.Number)); // SPARE-OK: only in the else of TryGetComponent: the trail has no number yet
                m_Assigned++;
                Mod.Log.Info($"TrailNumber [assign] {SkiLog.Ent(trail)}: number {write.Number} in the area of Welcome Sign {SkiLog.Ent(sign)} (" +
                             (!has ? "had none" : old.m_Sign != sign ? $"had {old.m_Number} in another area" : $"had {old.m_Number}, held by an older trail") + ")");
            }

            m_ShownNext.Clear();
            for (int i = 0; i < m_Ents.Count && i < m_ShownList.Count; i++)
            {
                if (m_ShownList[i] > 0)
                    m_ShownNext[m_Ents[i]] = m_ShownList[i];
            }
            if (!SameShown())
            {
                m_Shown.Clear();
                foreach (KeyValuePair<Entity, int> kv in m_ShownNext)
                    m_Shown[kv.Key] = kv.Value;
                m_Revision++;
            }
        }

        private bool SameShown()
        {
            if (m_Shown.Count != m_ShownNext.Count)
                return false;
            foreach (KeyValuePair<Entity, int> kv in m_ShownNext)
            {
                if (!m_Shown.TryGetValue(kv.Key, out int n) || n != kv.Value)
                    return false;
            }
            return true;
        }

        /// <summary>DUMP: the counts and every number.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  trail numbers: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled).Append(", passes ").Append(m_Passes)
              .Append(", assigned ").Append(m_Assigned).Append(';');
            if (m_Shown.Count == 0)
                sb.Append(" no numbered trail");
            foreach (KeyValuePair<Entity, int> kv in m_Shown)
                sb.Append(' ').Append(SkiLog.Ent(kv.Key)).Append(" = ").Append(kv.Value).Append(';');
            sb.Append('\n');
        }

    }
}
