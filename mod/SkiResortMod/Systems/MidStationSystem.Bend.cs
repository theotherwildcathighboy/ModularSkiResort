// The piece between the two halves of a mid station at an angle: roof, floor and rails around the corner (SkiGondolaMidBend).
// One prop per such pair, made from the pair and taken away with it. Never saved: a save holds nothing of it, and the first pass after a
// load stands it up again. It is not clickable and in nobody's way (PrefabLookup.SpawnLiveProp).
// It takes the color and the roof snow of the upper base station (SkiRoofSnowSystem). It carries the game's Lot, so the game levels the ground under it like under a building. That is drawn over the map's own ground,
// which stays as it is: without the prop the hill is back.
// Without the prefab the pair works the same, with open ground between the halves.
// Engine notes: EngineNotes/MidStationSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Surface = Game.Objects.Surface;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class MidStationSystem
    {
        internal const string BendPrefab = "SkiGondolaMidBend";

        /// <summary>The level ground under the piece, half of it, m: along the way up, and across.</summary>
        private static readonly float2 s_BendPad = new float2(4.9f, 6.7f);
        private const float PadSoftM = 8f;   // the game's soft edge around a lot (ObjectUtils.GetTerrainSmoothingWidth)

        internal struct BendProp
        {
            public Entity Base, Prop;
            public MidStationRules.Pose At;
            public ColorSet Colors;
            public bool Recolored;   // the player gave the station Colors
        }

        /// <summary>The pieces that stand now.</summary>
        internal IReadOnlyList<BendProp> Bends => m_Bends;

        private readonly List<BendProp> m_Bends = new List<BendProp>(2);
        private string m_BendName = BendPrefab;
        private bool m_BendLooked;            // the prefab was looked up in this load
        private bool m_BendLot = true;        // false = the test bridge wants a piece that levels nothing
        private EntityQuery m_ObjectPrefabs;
        private GearPrefab m_Bend;            // Prefab = Null: there is none

        /// <summary>A load: the game took every object away.</summary>
        private void ForgetBends()
        {
            m_Bends.Clear();
            m_BendLooked = false;
            m_BendName = BendPrefab;
            m_BendLot = true;
        }

        /// <summary>One piece for every pair at an angle whose halves stand close enough to the exact place.</summary>
        private void StandBends()
        {
            for (int i = m_Bends.Count - 1; i >= 0; i--)
                if (!WantsBend(m_Bends[i].Base, out MidStationRules.Pose at) || math.distancesq(at.Position, m_Bends[i].At.Position) > 1e-4f ||
                    math.dot(StationAlign.Axis(at.Rotation), StationAlign.Axis(m_Bends[i].At.Rotation)) < 0.99999f || !EntityManager.Exists(m_Bends[i].Prop))
                    RemoveBend(i);
            StandNewBends();
            for (int i = 0; i < m_Bends.Count; i++)
                TakeColors(i);
        }

        /// <summary>The player's own color of the station, or none, goes to the piece.</summary>
        private void TakeColors(int i)
        {
            BendProp b = m_Bends[i];
            bool recolored = EntityManager.TryGetBuffer(b.Base, isReadOnly: true, out DynamicBuffer<CustomMeshColor> of) && of.Length > 0 &&
                             EntityManager.IsComponentEnabled<CustomMeshColor>(b.Base);
            ColorSet colors = recolored ? of[0].m_ColorSet : default;
            if (recolored == b.Recolored && Same(colors, b.Colors) || !EntityManager.HasBuffer<CustomMeshColor>(b.Prop))
                return;
            b.Colors = colors;
            b.Recolored = recolored;
            m_Bends[i] = b;
            DynamicBuffer<CustomMeshColor> to = EntityManager.GetBuffer<CustomMeshColor>(b.Prop);
            to.Clear();
            if (recolored)
                to.Add(new CustomMeshColor { m_ColorSet = colors });
            EntityManager.SetComponentEnabled<CustomMeshColor>(b.Prop, recolored);
            EntityManager.AddComponent<BatchesUpdated>(b.Prop);   // perf-sync-ok: only when the player changed the station's color
        }

        private static bool Same(in ColorSet a, in ColorSet b) => a.m_Channel0 == b.m_Channel0 && a.m_Channel1 == b.m_Channel1 && a.m_Channel2 == b.m_Channel2;

        private void StandNewBends()
        {
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                Entity bas = m_Pairs[i].Base;
                if (m_Pairs[i].Bend == MidBend.Straight || m_Bends.Exists(b => b.Base == bas) || !WantsBend(bas, out MidStationRules.Pose at) || !HasBendPrefab())
                    continue;
                Mod.Log.Info($"MidStation [bend]: {m_BendName} goes between {SkiLog.Ent(m_Pairs[i].Top)} and {SkiLog.Ent(bas)}");
                Entity prop = PrefabLookup.SpawnLiveProp(EntityManager, m_Bend.Prefab, m_Bend.Live, m_Bend.Archetype, new Transform(at.Position, at.Rotation), 1);   // perf-sync-ok: once per mid station at an angle
                EntityManager.AddComponentData(prop, EntityManager.TryGetComponent(bas, out Surface snow) ? snow : default);   // perf-sync-ok: once per mid station at an angle
                if (m_BendLot)
                    EntityManager.AddComponent<Game.Buildings.Lot>(prop);   // perf-sync-ok: once per mid station at an angle
                m_Bends.Add(new BendProp { Base = bas, Prop = prop, At = at });
                if (m_BendLot)
                    RedrawGround(at);
                Mod.Log.Info($"MidStation [bend]: the piece between the halves {SkiLog.Ent(prop)} stands at ({at.Position.x:F1}, {at.Position.y:F1}, {at.Position.z:F1})" +
                             (m_BendLot ? "" : ", without level ground"));
            }
        }

        private bool WantsBend(Entity upperBase, out MidStationRules.Pose at)
        {
            at = default;
            int i = m_Pairs.FindIndex(p => p.Base == upperBase);
            if (i < 0 || !TryGetStation(m_Pairs[i].Top, out MidStationRules.Station<Entity> top) || !TryGetStation(upperBase, out MidStationRules.Station<Entity> bas) ||
                !MidStationRules.BendFits(top.At, top.Def, bas.At, bas.Def, m_Pairs[i].Bend))
                return false;
            at = MidStationRules.BendPose(top.At, top.Def, m_Pairs[i].Bend);
            return true;
        }

        private void RemoveBend(int i)
        {
            if (EntityManager.Exists(m_Bends[i].Prop) && !EntityManager.HasComponent<Deleted>(m_Bends[i].Prop))
                EntityManager.AddComponent<Deleted>(m_Bends[i].Prop);   // perf-sync-ok: only when such a pair is gone or moved
            RedrawGround(m_Bends[i].At);
            m_Bends.RemoveAt(i);
            Mod.Log.Info("MidStation [bend]: a piece between two halves is gone");
        }

        private void RemoveBends()
        {
            for (int i = m_Bends.Count - 1; i >= 0; i--)
                RemoveBend(i);
        }

        /// <summary>The game redraws the ground under the object only, not its soft edge.</summary>
        private void RedrawGround(in MidStationRules.Pose at)
        {
            float2 half = math.length(s_BendPad) + PadSoftM;
            var box = new Bounds2(at.Position.xz - half, at.Position.xz + half);
            World.GetOrCreateSystemManaged<TerrainSystem>().OnAreaChanged(in box);
        }

        private bool HasBendPrefab()
        {
            if (m_BendLooked)
                return m_Bend.Prefab != Entity.Null;
            m_BendLooked = true;
            m_Bend = PrefabLookup.FindGear(World.GetOrCreateSystemManaged<PrefabSystem>(),
                m_ObjectPrefabs, EntityManager, m_BendName);
            if (m_Bend.Prefab == Entity.Null)
            {
                Mod.Log.Warn($"MidStation [bend]: no prefab {m_BendName}, the ground between two halves at an angle stays open");
                return false;
            }
            if (!m_BendLot)
                return true;
            // Without this the game levels nothing under an object that is no building (BuildingUtils.CalculateLotInfo). The game makes the data of
            // a prefab again at every start.
            var pad = new BuildingTerraformData
            {
                m_FlatX0 = -s_BendPad.x, m_FlatX1 = s_BendPad.x, m_FlatZ0 = -s_BendPad.y, m_FlatZ1 = s_BendPad.y,
                m_Smooth = new float4(-s_BendPad, s_BendPad),
            };
            if (EntityManager.HasComponent<BuildingTerraformData>(m_Bend.Prefab))
                EntityManager.SetComponentData(m_Bend.Prefab, pad);
            else
                EntityManager.AddComponentData(m_Bend.Prefab, pad);   // perf-sync-ok: once per load at most
            return true;
        }

        /// <summary>The test bridge, by reflection: another prefab as a stand-in for the piece until the next load ("" = the real one, "off" =
        /// none), with or without level ground.</summary>
        internal string DevBend(string prefab, bool lot)
        {
            Mod.Log.Info($"MidStation [bend]: test: {m_Bends.Count} piece(s) go, then '{prefab}', level ground {lot}");
            RemoveBends();
            m_BendLot = lot;
            m_BendName = string.IsNullOrEmpty(prefab) ? BendPrefab : prefab;
            m_Bend = default;
            m_BendLooked = prefab == "off";
            StandBends();
            Mod.Log.Info($"MidStation [bend]: test: {m_Bends.Count} piece(s) of {m_BendName} stand");
            return $"{m_Bends.Count} piece(s) of {m_BendName}, level ground {(lot ? "on" : "off")}";
        }
    }
}
