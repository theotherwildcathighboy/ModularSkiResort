// The avalanche cloud's prefabs (1.1 T357), made in code and registered by SkiAvalancheCloudSystem in OnGamePreload (before the load's
// deserialization, the LiftLineIconAsset precedent, GameManager.cs:1021-1028). Nothing of ours is saved: the prefabs only exist so that
// short-lived, never-saved owner entities can show a vanilla VFX graph (EngineNotes/SkiAvalancheCloudSystem.md).
//   SkiAvalancheCloudVFX<g>   an EffectPrefab per graph g of AvalancheCloudRules.Graphs: a VFX component on the vanilla graph of that
//                             EffectPrefab (its VisualEffectAsset, copied by reference), our own m_MaxCount (CloudMaxCount, not the vanilla
//                             prefab's 128 that chimneys share), no conditions, m_DisableDistanceCulling true (EffectData.m_OwnerCulling
//                             false, EffectPrefab.cs:44): an owner without CullingInfo is never NearCamera, so an owner-culled effect could
//                             never turn on (EffectControlSystem.cs:224-231); a not-owner-culled one is distance-checked on its own 1 m
//                             bounds instead (SearchSystem.cs:426-455) and kept in the effect search tree (:295-311, :129-145).
//   SkiAvalancheCloud<g>      the carrier: a TransformPrefab with one EffectSource row (that EffectPrefab, the graph's base scale,
//                             intensity 1, no parent mesh, no animation). EffectSource gives the prefab its Effect buffer
//                             (EffectSource.cs:47-51, :71-98), the list EffectControlSystem walks for an owner's PrefabRef (:193-240).
//   SkiAvalancheRumbleSFX     an EffectPrefab with an SFX component copied field by field from vanilla BuildingCollapseSFX (the loop,
//                             100-300 m, 3 s fades), without its Collapsing condition (that needs a Destroyed owner,
//                             EffectControlData.cs:574-580). Its carrier SkiAvalancheRumble rides the same owner path.
// VFXSystem gives each VFXData prefab its slot only in Initialize, at its first update after every load's PreDeserialize
// (VFXSystem.cs:120-160, :296-318). A prefab added later keeps m_Index 0 and would draw into another effect's graph, so the system spawns
// only when VFXData.m_MaxCount reads CloudMaxCount (Initialize wrote it) and the carrier's Effect buffer has its row (LateInitialize ran).

using System.Collections.Generic;
using Colossal.Entities;
using Game.Prefabs;
using Game.Prefabs.Effects;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal static class AvalancheCloudAsset
    {
        internal const string EffectPrefix = "SkiAvalancheCloudVFX";
        internal const string CarrierPrefix = "SkiAvalancheCloud";
        internal const string RumbleEffectName = "SkiAvalancheRumbleSFX";
        internal const string RumbleCarrierName = "SkiAvalancheRumble";
        internal const string RumbleSourceName = "BuildingCollapseSFX";

        internal static string EffectName(int graph) => EffectPrefix + graph;
        internal static string CarrierName(int graph) => CarrierPrefix + graph;

        /// <summary>A registered prefab of ours by type and name, or Entity.Null.</summary>
        internal static Entity Find(PrefabSystem prefabs, string type, string name)
        {
            // PrefabID name-only: code-made (AddPrefab below: no asset, so no hash)
            if (prefabs.TryGetPrefab(new PrefabID(type, name), out PrefabBase p) && p != null && prefabs.TryGetEntity(p, out Entity e))
                return e;
            return Entity.Null;
        }

        internal static Entity Carrier(PrefabSystem prefabs, int graph) => Find(prefabs, nameof(TransformPrefab), CarrierName(graph));
        internal static Entity EffectOf(PrefabSystem prefabs, int graph) => Find(prefabs, nameof(EffectPrefab), EffectName(graph));
        internal static Entity RumbleCarrier(PrefabSystem prefabs) => Find(prefabs, nameof(TransformPrefab), RumbleCarrierName);

        /// <summary>Registers what is missing (a second load finds the first one's prefabs). The vanilla sources are found by name among
        /// the effect prefabs (<paramref name="effectPrefabs"/>: every EffectData entity). <paramref name="report"/> is one log sentence.
        /// True when graph 0 (the default) has its pair.</summary>
        internal static bool Register(PrefabSystem prefabs, EntityQuery effectPrefabs, out string report)
        {
            var wanted = new HashSet<string>(AvalancheCloudRules.Graphs) { RumbleSourceName };
            var byName = new Dictionary<string, EffectPrefab>();
            using (NativeArray<Entity> es = effectPrefabs.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    if (prefabs.TryGetPrefab(e, out EffectPrefab p) && p != null && wanted.Contains(p.name) && !byName.ContainsKey(p.name))
                        byName[p.name] = p;
                }
            }
            var made = new List<string>();
            var problems = new List<string>();
            for (int g = 0; g < AvalancheCloudRules.Graphs.Length; g++)
            {
                if (Carrier(prefabs, g) != Entity.Null)
                    continue;
                string source = AvalancheCloudRules.Graphs[g];
                if (!byName.TryGetValue(source, out EffectPrefab src) || !src.TryGet(out VFX srcVfx) || srcVfx.m_Effect == null)
                {
                    problems.Add($"vanilla {source} (or its VFX graph) not found");
                    continue;
                }
                Entity had = EffectOf(prefabs, g);
                EffectPrefab fx = null;
                if (had != Entity.Null)
                {
                    // an earlier load registered the effect but not its carrier
                    if (!prefabs.TryGetPrefab(had, out fx) || fx == null)
                    {
                        problems.Add($"{EffectName(g)} is registered but not an EffectPrefab");
                        continue;
                    }
                }
                else
                {
                    fx = ScriptableObject.CreateInstance<EffectPrefab>();
                    fx.name = EffectName(g);
                    fx.m_Conditions = new EffectCondition();
                    fx.m_DisableDistanceCulling = true;
                    VFX vfx = fx.AddComponent<VFX>();
                    vfx.m_Effect = srcVfx.m_Effect;
                    vfx.m_MaxCount = AvalancheCloudRules.CloudMaxCount;
                    if (!prefabs.AddPrefab(fx))
                    {
                        problems.Add($"AddPrefab rejected {fx.name}");
                        continue;
                    }
                }
                if (AddCarrier(prefabs, CarrierName(g), fx, AvalancheCloudRules.BaseScale(g)))
                    made.Add($"{CarrierName(g)} ({source})");
                else
                    problems.Add($"AddPrefab rejected {CarrierName(g)}");
            }
            if (RumbleCarrier(prefabs) == Entity.Null)
            {
                if (byName.TryGetValue(RumbleSourceName, out EffectPrefab rs) && rs.TryGet(out SFX sfx) && sfx.m_AudioClip != null)
                {
                    EffectPrefab rumble = ScriptableObject.CreateInstance<EffectPrefab>();
                    rumble.name = RumbleEffectName;
                    rumble.m_Conditions = new EffectCondition();
                    rumble.m_DisableDistanceCulling = true;   // tree-managed like the clouds (the owner has no CullingInfo)
                    CopySfx(sfx, rumble.AddComponent<SFX>());
                    if (prefabs.AddPrefab(rumble) && AddCarrier(prefabs, RumbleCarrierName, rumble, 1f))
                        made.Add($"{RumbleCarrierName} ({RumbleSourceName})");
                    else
                        problems.Add($"AddPrefab rejected {RumbleEffectName} or {RumbleCarrierName}");
                }
                else
                {
                    problems.Add($"vanilla {RumbleSourceName} (or its clip) not found: no rumble");
                }
            }
            bool ok = Carrier(prefabs, 0) != Entity.Null;
            report = (made.Count > 0 ? "registered " + string.Join(", ", made) : "nothing new to register") +
                     (problems.Count > 0 ? "; " + string.Join("; ", problems) : "");
            return ok;
        }

        private static bool AddCarrier(PrefabSystem prefabs, string name, EffectPrefab effect, float scale)
        {
            TransformPrefab carrier = ScriptableObject.CreateInstance<TransformPrefab>();
            carrier.name = name;
            EffectSource source = carrier.AddComponent<EffectSource>();
            source.m_Effects = new List<EffectSource.EffectSettings>
            {
                new EffectSource.EffectSettings
                {
                    m_Effect = effect,
                    m_PositionOffset = float3.zero,
                    m_Rotation = quaternion.identity,
                    m_Scale = new float3(scale),
                    m_Intensity = 1f,
                    m_ParentMesh = 0,        // FindBoneIndex(.., boneID 0, ..) = -1: no bone (RenderingUtils.cs:212-254)
                    m_AnimationIndex = -1,   // no EffectAnimation (EffectTransformSystem.cs:229)
                },
            };
            source.m_AnimationCurves = new List<EffectSource.AnimationProperties>();
            return prefabs.AddPrefab(carrier);
        }

        /// <summary>Every public field of vanilla's SFX (Game.Prefabs.Effects/SFX.cs:14-46), by assignment: the clip and the curve stay
        /// the same objects (no JsonUtility round trip).</summary>
        private static void CopySfx(SFX from, SFX to)
        {
            to.m_AudioClip = from.m_AudioClip;
            to.m_Volume = from.m_Volume;
            to.m_Pitch = from.m_Pitch;
            to.m_SpatialBlend = from.m_SpatialBlend;
            to.m_Doppler = from.m_Doppler;
            to.m_Spread = from.m_Spread;
            to.m_RolloffMode = from.m_RolloffMode;
            to.m_MinMaxDistance = from.m_MinMaxDistance;
            to.m_Loop = from.m_Loop;
            to.m_MixerGroup = from.m_MixerGroup;
            to.m_Priority = from.m_Priority;
            to.m_RolloffCurve = from.m_RolloffCurve;
            to.m_SourceSize = from.m_SourceSize;
            to.m_FadeTimes = from.m_FadeTimes;
            to.m_RandomStartTime = from.m_RandomStartTime;
        }

        /// <summary>Ready to spawn graph <paramref name="graph"/>: the carrier's Effect buffer holds its row (EffectSource.LateInitialize
        /// ran) and VFXSystem.Initialize indexed the effect (it writes VFXData.m_MaxCount, VFXSystem.cs:146-151). Why not, else null.</summary>
        internal static string NotReady(PrefabSystem prefabs, EntityManager em, int graph)
        {
            Entity carrier = Carrier(prefabs, graph), fx = EffectOf(prefabs, graph);
            if (carrier == Entity.Null || fx == Entity.Null)
                return "not registered";
            if (!em.HasBuffer<Game.Prefabs.Effect>(carrier) || em.GetBuffer<Game.Prefabs.Effect>(carrier, true).Length == 0)
                return "carrier not initialized";
            if (!em.TryGetComponent(fx, out VFXData data) || data.m_MaxCount != AvalancheCloudRules.CloudMaxCount)
                return "VFXSystem has not indexed the effect yet";
            return null;
        }

        /// <summary>Bridge look test: the carriers' row scale = base scale x <paramref name="mul"/>. Prefab data of ours; an instance
        /// reads its row when it turns on (EffectTransformSystem.cs:126-160), so only new clouds change.</summary>
        internal static int SetScaleMul(PrefabSystem prefabs, EntityManager em, float mul)
        {
            int n = 0;
            for (int g = 0; g < AvalancheCloudRules.Graphs.Length; g++)
            {
                Entity c = Carrier(prefabs, g);
                if (c == Entity.Null || !em.HasBuffer<Game.Prefabs.Effect>(c))
                    continue;
                DynamicBuffer<Game.Prefabs.Effect> rows = em.GetBuffer<Game.Prefabs.Effect>(c);
                for (int i = 0; i < rows.Length; i++)
                {
                    Game.Prefabs.Effect r = rows[i];
                    r.m_Scale = new float3(AvalancheCloudRules.BaseScale(g) * mul);
                    rows[i] = r;
                    n++;
                }
            }
            return n;
        }
    }
}
