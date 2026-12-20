// The attractiveness recompute's park walk, kept as a scope of our own buildings (r249). The full walk reads every Game.Buildings.Park
// building of the city (one CompleteDependencyBeforeRO<PrefabRef> and a chunk walk) and keeps ours: the Welcome Signs, the lodges, the top-level
// ski schools, patrol huts and bus depots. This record keeps that result in walk order. The next recompute replays it in O(ours) while
// nothing structural happened to a Park building since the walk: Park's order version (EntityManager.GetComponentOrderVersion) moves
// on every create, destroy and archetype change of a Park entity (a tag such as Updated, Deleted, Temp, Owner, Destroyed). With the
// version unmoved the chunks hold the same entities in the same order, so a fresh walk would give exactly the recorded list.
// The catalog generation covers a re-resolved prefab set (a lodge imported mid-session). A load, the first recompute and any doubt walk.
// Pure file: System and System.Collections.Generic only (tests/ResortBatch ParkScopeTests runs the walk and the replay on model cities).

using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class ParkScopeRules
    {
        /// <summary>One park building's part in the scope. None = not ours (the walk skips it).</summary>
        public enum Role : byte
        {
            None = 0,
            Sign = 1,
            Lodge = 2,        // a lodge without Owner: a live lodge and a top-level building
            LodgeOwned = 3,   // a lodge with Owner: a live lodge only (counted for no area)
            School = 4,
            Patrol = 5,
            Depot = 6,
        }

        /// <summary>The walk's test for one Park building, in the walk's order of precedence: the sign set first, then the lodges (owned or not),
        /// then a top-level (no Owner) school, patrol hut or depot.</summary>
        public static Role Classify(bool sign, bool lodge, bool school, bool patrol, bool depot, bool owned)
        {
            if (sign)
                return Role.Sign;
            if (lodge)
                return owned ? Role.LodgeOwned : Role.Lodge;
            if (owned)
                return Role.None;
            if (school)
                return Role.School;
            if (patrol)
                return Role.Patrol;
            return depot ? Role.Depot : Role.None;
        }

        /// <summary>The recorded walk may be replayed: it exists for this load and neither the Park order version nor the catalog generation moved
        /// since it was taken.</summary>
        public static bool Replay(bool recorded, uint orderAtWalk, uint orderNow, int catalogAtWalk, int catalogNow) =>
            recorded && orderAtWalk == orderNow && catalogAtWalk == catalogNow;
    }

    /// <summary>The last full park walk's hits in walk order, with the keys that make a replay exact. T = Entity in the system,
    /// EntityRef in the test host.</summary>
    public sealed class ParkScope<T>
    {
        private readonly List<T> m_Buildings = new List<T>(16);
        private readonly List<ParkScopeRules.Role> m_Roles = new List<ParkScopeRules.Role>(16);
        private bool m_Recorded;
        private uint m_Order;
        private int m_Catalog;

        /// <summary>Full walks and replays since the last Clear (the [cost] line and the DUMP).</summary>
        public int Walks, Replays;

        public int Count => m_Buildings.Count;
        public T BuildingAt(int i) => m_Buildings[i];
        public ParkScopeRules.Role RoleAt(int i) => m_Roles[i];

        /// <summary>A load: forget the record and the counts. The next recompute walks.</summary>
        public void Clear()
        {
            m_Buildings.Clear();
            m_Roles.Clear();
            m_Recorded = false;
            Walks = Replays = 0;
        }

        /// <summary>Forget the record only (a replay found a building gone: the next one walks).</summary>
        public void Invalidate() => m_Recorded = false;

        public bool CanReplay(uint orderNow, int catalogNow) => ParkScopeRules.Replay(m_Recorded, m_Order, orderNow, m_Catalog, catalogNow);

        /// <summary>Start of a full walk, with the keys read BEFORE it (a change during the walk then shows at the next recompute).</summary>
        public void BeginWalk(uint order, int catalog)
        {
            m_Buildings.Clear();
            m_Roles.Clear();
            m_Order = order;
            m_Catalog = catalog;
            m_Recorded = false;
            Walks++;
        }

        /// <summary>One hit of the walk (Role.None is not recorded).</summary>
        public void Add(T building, ParkScopeRules.Role role)
        {
            if (role == ParkScopeRules.Role.None)
                return;
            m_Buildings.Add(building);
            m_Roles.Add(role);
        }

        /// <summary>The walk finished without an exception: the record may be replayed.</summary>
        public void EndWalk() => m_Recorded = true;
    }
}
