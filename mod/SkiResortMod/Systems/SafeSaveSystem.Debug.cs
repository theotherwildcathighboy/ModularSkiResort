#if SKI_DEV
// Dev builds only (SKI_DEV, SkiResortMod.csproj): the published Release DLL does not contain this file.
// SafeSaveSystem: the seams of the test bridge (op `safesave`): a read, the switch, a fault at a named step, and the comparison of every
// guest on the hill right before and right after each save.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Citizens;
using Game.Creatures;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SafeSaveSystem
    {
        private string m_DevSite;
        private int m_DevTimes, m_DevSaves, m_DevDiffer;
        private readonly Dictionary<Entity, uint> m_DevWas = new Dictionary<Entity, uint>();
        private readonly Dictionary<Entity, uint> m_DevIs = new Dictionary<Entity, uint>();

        /// <summary>Steps a fault can be asked for: read, flags, take, give.</summary>
        public string DevFault(string site, int times)
        {
            m_DevSite = site;
            m_DevTimes = times;
            return DevRead();
        }

        /// <summary>On clears the fault of the session too.</summary>
        public string DevSwitch(bool on)
        {
            m_Book.Off = !on;
            return DevRead();
        }

        public string DevRead()
        {
            var load = World.GetExistingSystemManaged<SafeSaveLoadSystem>();
            Print(m_DevIs);
            uint sum = 0;
            foreach (uint h in m_DevIs.Values)
                sum ^= h;
            var s = new StringBuilder();
            s.Append("{\"off\":").Append(m_Book.Off ? "true" : "false").Append(",\"pending\":").Append(m_Book.Pending ? "true" : "false")
                .Append(",\"guestsNow\":").Append(m_DevIs.Count).Append(",\"printNow\":\"").Append(sum.ToString("x8", CultureInfo.InvariantCulture)).Append('"')
                .Append(",\"saves\":").Append(m_DevSaves).Append(",\"savesThatDiffer\":").Append(m_DevDiffer)
                .Append(",\"lastGuests\":").Append(m_Book.Guests).Append(",\"lastVehicles\":").Append(m_Book.Vehicles).Append(",\"lastCitizens\":").Append(m_Book.Citizens)
                .Append(",\"seatedAgain\":").Append(load?.SeatedAgain ?? -1).Append(",\"boxesDeleted\":").Append(load?.BoxesDeleted ?? -1).Append('}');
            return s.ToString();
        }

        partial void DevThrow(string step)
        {
            if (m_DevTimes <= 0 || step != m_DevSite)
                return;
            m_DevTimes--;
            throw new InvalidOperationException("dev fault at " + step);
        }

        partial void DevBefore() => Print(m_DevWas);

        partial void DevAfter()
        {
            m_DevSaves++;
            Print(m_DevIs);
            int differ = 0;
            foreach (KeyValuePair<Entity, uint> was in m_DevWas)
                if (!m_DevIs.TryGetValue(was.Key, out uint now) || now != was.Value)
                    differ++;
            if (differ == 0 && m_DevIs.Count == m_DevWas.Count)
                return;
            m_DevDiffer++;
            Mod.Log.Warn($"Safe save [dev]: {differ} of {m_DevWas.Count} guest(s) differ after the save ({m_DevIs.Count} now)");
        }

        /// <summary>One number per guest: its flags and timer, its seat, its path state and blocker, and how many components it, its vehicle and its citizen have.</summary>
        private void Print(Dictionary<Entity, uint> into)
        {
            into.Clear();
            EntityManager em = EntityManager;
            using (NativeArray<Entity> bodies = m_Riders.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in bodies)
                {
                    CurrentVehicle seat = em.GetComponentData<CurrentVehicle>(c);
                    Entity v = seat.m_Vehicle;
                    if (!em.HasComponent<SkiCustodyVehicle>(v))
                        continue;
                    Game.Creatures.Resident r = em.GetComponentData<Game.Creatures.Resident>(c);
                    Entity z = r.m_Citizen;
                    uint a = math.hash(new uint4((uint)r.m_Flags, (uint)r.m_Timer, (uint)seat.m_Flags, (uint)v.Index));
                    uint b = math.hash(new uint4((uint)Count(em, c), (uint)Count(em, v), (uint)Count(em, z), (uint)z.Index));
                    uint tags = (em.HasComponent<AmusementRideCart>(v) ? 1u : 0u) | (em.HasComponent<EngagedInActivity>(z) ? 2u : 0u);
                    SafeSaveValues kept = ValuesOf(c, r, seat);
                    uint walk = math.hash(new uint4(kept.PathState, kept.BlockerKind, (uint)(kept.Blocker >> 32), (uint)kept.Blocker));
                    into[c] = math.hash(new uint4(a, b, tags ^ walk, (uint)c.Index));
                }
            }
        }

        private static int Count(EntityManager em, Entity e) => em.Exists(e) ? em.GetComponentCount(e) : 0;
    }
}
#endif
