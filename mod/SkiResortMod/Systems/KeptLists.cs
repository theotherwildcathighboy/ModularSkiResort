// KeptLists: our objects by group (buildings, unowned net edges, areas) and kind (SkiRulesKind as int), kept from ONE city walk
// (SkiRulesStampSystem's load census) plus every object of ours seen Created after it. The Sync intake and its [assets] line read
// these instead of walking every building, net edge and area of the city again with four EntityManager calls per entity (r248).
// Each entity is held once. A reader filters the dead ones (deleted, gone, Temp) and re-checks the kind, so a stale entry costs a
// skip, never a wrong verdict. Valid is false until the walk ended and after Invalidate: the reader then walks the city itself.
// Pure: no ECS, no Game types. Test host: tests/BindingBatch (PerfScaleTests.cs, "kept lists" checks against a full walk).

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public sealed class KeptLists<T> where T : IEquatable<T>
    {
        /// <summary>Groups, in the order the old intake walked its queries (buildings, then lift edges, then areas).</summary>
        public const int Buildings = 0, Edges = 1, Areas = 2, GroupCount = 3;

        private readonly List<T>[] m_Entities = new List<T>[GroupCount];
        private readonly List<int>[] m_Kinds = new List<int>[GroupCount];
        private readonly HashSet<T> m_Seen = new HashSet<T>();

        /// <summary>The walk ended and nothing invalidated the lists since. False = the reader walks the city.</summary>
        public bool Valid { get; private set; }

        /// <summary>Entities added after the walk (the Created watch). Dev read for the intake line.</summary>
        public int AddedAfterWalk { get; private set; }

        public KeptLists()
        {
            for (int g = 0; g < GroupCount; g++)
            {
                m_Entities[g] = new List<T>(64);
                m_Kinds[g] = new List<int>(64);
            }
        }

        /// <summary>Empties the lists and marks them invalid (a load, or the start of a walk).</summary>
        public void Clear()
        {
            for (int g = 0; g < GroupCount; g++)
            {
                m_Entities[g].Clear();
                m_Kinds[g].Clear();
            }
            m_Seen.Clear();
            Valid = false;
            AddedAfterWalk = 0;
        }

        /// <summary>The walk filled the lists: from now on readers may trust them, and Add counts as a Created-watch add.</summary>
        public void EndWalk() => Valid = true;

        /// <summary>Something the lists cannot follow happened: drop them, the next reader walks the city.</summary>
        public void Invalidate() => Clear();

        /// <summary>Adds an entity of ours (kind &gt;= 0) once. False for kind &lt; 0, a bad group or an entity already held.</summary>
        public bool Add(int group, T entity, int kind)
        {
            if (kind < 0 || group < 0 || group >= GroupCount || !m_Seen.Add(entity))
                return false;
            m_Entities[group].Add(entity);
            m_Kinds[group].Add(kind);
            if (Valid)
                AddedAfterWalk++;
            return true;
        }

        public int Count(int group) => m_Entities[group].Count;
        public T EntityAt(int group, int i) => m_Entities[group][i];
        public int KindAt(int group, int i) => m_Kinds[group][i];

        /// <summary>Entities held per kind (index = kind), every group. <paramref name="into"/> is cleared first; kinds past its end are not counted.</summary>
        public void CountKinds(int[] into)
        {
            Array.Clear(into, 0, into.Length);
            for (int g = 0; g < GroupCount; g++)
                foreach (int k in m_Kinds[g])
                    if (k >= 0 && k < into.Length)
                        into[k]++;
        }

        /// <summary>Appends, in group order, every held entity whose kind is in <paramref name="kindMask"/> (bit = 1 &lt;&lt; kind) and that
        /// <paramref name="live"/> accepts (null = all). Returns how many were appended.</summary>
        public int CopyKinds(int kindMask, List<T> into, Func<T, bool> live)
        {
            int n = 0;
            for (int g = 0; g < GroupCount; g++)
                n += CopyGroup(g, kindMask, into, live);
            return n;
        }

        /// <summary>CopyKinds for one group.</summary>
        public int CopyGroup(int group, int kindMask, List<T> into, Func<T, bool> live)
        {
            int n = 0;
            List<T> es = m_Entities[group];
            List<int> ks = m_Kinds[group];
            for (int i = 0; i < es.Count; i++)
            {
                int k = ks[i];
                if (k < 0 || k >= 31 || (kindMask & (1 << k)) == 0 || (live != null && !live(es[i])))
                    continue;
                into.Add(es[i]);
                n++;
            }
            return n;
        }
    }
}
