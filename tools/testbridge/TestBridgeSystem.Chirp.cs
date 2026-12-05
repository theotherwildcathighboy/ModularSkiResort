// 1.1 T321 (H-D) dev op on the ski areas' vanilla chirps (SkiChirpSystem, reflection: the bridge does not reference the mod). Dev bridge
// code, never player code.
// Op {op:"chirp", action:...}:
//   fire  {kind: a SkiChirpKind name | "all" (default)}: SkiChirpSystem.DevFire. One chirp of that kind (or of all 11) goes into the game's
//         CreateChirpSystem queue at once, past the Options toggle and the rate rules, with the real senders where the city has them.
//         Reply: the mod's JSON (catalog, fired [kind, prefab, sender, target], skipped [kind, why], count). The chirps appear in Chirper on
//         the next simulation frames: run `chirp list` after a short wait.
//   list  {n (30)}: the chirps in the world whose prefab name starts with "SkiChirp", newest first. Per chirp: entity, prefab, sender
//         (entity, the account prefab or "citizen"), lifePath (the sender citizen's LifePathEntry buffer holds this chirp), links (the
//         ChirpEntity targets: entity and prefab), variant (RandomLocalizationIndex), text (the active dictionary's text of that variant,
//         {LINK_k} left in), frame (m_CreationFrame), likes. Also the count of every chirp in the world (vanilla evicts above about 100).
//   read  SkiChirpSystem.DevRead: armed, toggle, catalog, today's sends, the queue, the drop counters.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Triggers;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const string ChirpPrefabPrefix = "SkiChirp";
        private object m_ChirpSystem;
        private Type m_ChirpType;

        private object ChirpCall(string method, params object[] args)
        {
            if (m_ChirpSystem == null)
            {
                m_ChirpType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiChirpSystem")).FirstOrDefault(t => t != null)
                    ?? throw new InvalidOperationException("SkiChirpSystem is not loaded (the mod is older than 1.1 T321)");
                m_ChirpSystem = World.GetExistingSystemManaged(m_ChirpType) ?? throw new InvalidOperationException("SkiChirpSystem is not registered");
            }
            MethodInfo m = m_ChirpType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException($"SkiChirpSystem has no public method {method} (the mod is older than this bridge)");
            return m.Invoke(m_ChirpSystem, args);
        }

        private JObject ChirpCommand(JObject args)
        {
            string action = (string)args["action"] ?? "list";
            switch (action)
            {
                case "fire": return JObject.Parse((string)ChirpCall("DevFire", (string)args["kind"] ?? "all"));
                case "read": return JObject.Parse((string)ChirpCall("DevRead"));
                case "list": return ChirpList((int?)args["n"] ?? 30);
                default: throw new ArgumentException($"chirp: unknown action {action} (fire, list, read)");
            }
        }

        private JObject ChirpList(int n)
        {
            EntityManager em = EntityManager;
            // The active dictionary by reflection: the bridge does not reference Colossal.Localization.
            object lm = GameManager.instance == null ? null : typeof(GameManager).GetProperty("localizationManager")?.GetValue(GameManager.instance);
            object dict = lm?.GetType().GetProperty("activeDictionary")?.GetValue(lm);
            MethodInfo tryGet = dict?.GetType().GetMethod("TryGetValue", new[] { typeof(string), typeof(string).MakeByRefType() });
            var rows = new List<(uint frame, JObject row)>();
            int all = 0;
            using (EntityQuery q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Triggers.Chirp>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>()))
            using (NativeArray<Entity> chirps = q.ToEntityArray(Allocator.Temp))
            {
                all = chirps.Length;
                foreach (Entity e in chirps)
                {
                    string prefab = PrefabNameOf(e) ?? "";
                    if (!prefab.StartsWith(ChirpPrefabPrefix, StringComparison.Ordinal))
                        continue;
                    Game.Triggers.Chirp c = em.GetComponentData<Game.Triggers.Chirp>(e);
                    Entity sender = c.m_Sender;
                    string senderKind = sender == Entity.Null ? "none"
                        : em.HasComponent<Citizen>(sender) ? "citizen"
                        : PrefabNameOf(sender) ?? "?";
                    bool lifePath = false;
                    if (sender != Entity.Null && em.HasBuffer<LifePathEntry>(sender))
                    {
                        DynamicBuffer<LifePathEntry> lp = em.GetBuffer<LifePathEntry>(sender, true);
                        for (int i = 0; i < lp.Length && !lifePath; i++)
                            lifePath = lp[i].m_Entity == e;
                    }
                    var links = new JArray();
                    if (em.HasBuffer<ChirpEntity>(e))
                    {
                        DynamicBuffer<ChirpEntity> ce = em.GetBuffer<ChirpEntity>(e, true);
                        for (int i = 0; i < ce.Length; i++)
                            links.Add(new JObject { ["entity"] = EntityId(ce[i].m_Entity), ["prefab"] = PrefabNameOf(ce[i].m_Entity) });
                    }
                    int variant = -1;
                    if (em.HasBuffer<RandomLocalizationIndex>(e))
                    {
                        DynamicBuffer<RandomLocalizationIndex> ri = em.GetBuffer<RandomLocalizationIndex>(e, true);
                        if (ri.Length > 0)
                            variant = ri[0].m_Index;
                    }
                    string id = "SkiResort.Chirp[" + prefab.Substring(ChirpPrefabPrefix.Length) + "]";
                    string text = null;
                    if (tryGet != null && variant >= 0)
                    {
                        object[] p = { id + ":" + variant, null };
                        if ((bool)tryGet.Invoke(dict, p))
                            text = (string)p[1];
                    }
                    rows.Add((c.m_CreationFrame, new JObject
                    {
                        ["entity"] = EntityId(e),
                        ["prefab"] = prefab,
                        ["sender"] = EntityId(sender),
                        ["senderKind"] = senderKind,
                        ["lifePath"] = lifePath,
                        ["links"] = links,
                        ["variant"] = variant,
                        ["text"] = text,
                        ["frame"] = c.m_CreationFrame,
                        ["likes"] = c.m_Likes,
                    }));
                }
            }
            var list = new JArray();
            foreach (var r in rows.OrderByDescending(r => r.frame).Take(Math.Max(1, n)))
                list.Add(r.row);
            return new JObject { ["chirpsInWorld"] = all, ["ours"] = rows.Count, ["list"] = list };
        }
    }
}
