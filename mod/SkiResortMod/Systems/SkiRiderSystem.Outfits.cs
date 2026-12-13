// SkiRiderSystem.Outfits: our skiers and boarders wear winter outfits. The rule is SkiOutfitRules (pure, header there):
// outfit = seed + Cold; never write MeshGroup (a PIPELINE idiom). Vanilla's MeshGroupSystem re-picks the character from the two
// saved fields on the next Updated / BatchesUpdated.
// WHERE: when the citizen becomes our skier, before anyone sees it. Every intake path seats through Board (the arrival intercept, the
// family take, the outing take, the patroller), and Board dresses first: its seat set adds Updated + BatchesUpdated in the same frame and
// the intake hides the rider at once, so the change happens out of sight. The adoption paths dress too (a save from before this round, a
// skier on a run or a boot walk at the load, a skier who comes off a ski carrier into a line: Adopted), with BatchesUpdated added here.
// Only in season (the lift's area not closed for the season: the same signal that gives the boot walk its skis) and only for our riders:
// street clothes everywhere else and in summer. The creature keeps the outfit until it despawns (its next trip spawns from the citizen's
// own seed again); without the mod it keeps it the same way.
// Tables: one per human prefab, built on the loading screen (OnGameLoadingComplete), one "Riders [outfits]" line with the warm pool of each.
// LOG DISCIPLINE: the table line per load, the first dress of a load, an EXCEPTION line that switches only the outfits off for the load;
// the dress runs inside timed regions (the intercept pass), so its lines go through LogAfterFrame.
// Engine notes: EngineNotes/SkiRiderSystem.Outfits.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private sealed class OutfitEntry
        {
            public string Name;
            public SkiOutfitRules.Table Table;   // null: no Cold block for our riders (logged)
            public List<string> Meshes, Overlays;  // per character of the target block (the bridge's detail)
        }

        private readonly Dictionary<Entity, OutfitEntry> m_Outfits = new Dictionary<Entity, OutfitEntry>();
        private bool m_OutfitsOn = true;       // dev switch (bridge op outfits {on}); memory only
        private bool m_OutfitsBroken;          // an exception or a vanilla enum that moved: off until the next load
        private bool m_OutfitFirstLogged;
        private int m_DressReseeded, m_DressColdOnly, m_DressKept, m_DressNoWarm, m_DressNoSeed, m_DressNoTable, m_DressOffSeason, m_DressSkipped;
        private int m_DressBoard, m_DressAdopt;

        /// <summary>Per load: the counters and the first-dress line start over (ForgetAll).</summary>
        private void ForgetOutfits()
        {
            m_OutfitFirstLogged = false;
            m_DressReseeded = m_DressColdOnly = m_DressKept = m_DressNoWarm = m_DressNoSeed = m_DressNoTable = m_DressOffSeason = m_DressSkipped = 0;
            m_DressBoard = m_DressAdopt = 0;
            m_DressQueue.Clear();
        }

        // ================================================================ tables

        /// <summary>On the loading screen of a Game load: one table per human prefab and the "Riders [outfits]" line. Never throws (a
        /// failure switches the outfits off for the load with one line).</summary>
        private void BuildOutfitTables()
        {
            m_Outfits.Clear();
            m_OutfitsBroken = false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                string moved = MirrorDrift();
                if (moved != null)
                {
                    m_OutfitsBroken = true;
                    Mod.Log.Error($"!!! Riders [outfits]: the vanilla {moved} no longer matches SkiOutfitRules (a game patch): winter outfits off " +
                                  "this load; riders keep their own clothes");
                    return;
                }
                EntityManager em = EntityManager;
                EntityQuery humans = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(),
                                                    ComponentType.ReadOnly<CharacterElement>(), ComponentType.ReadOnly<SubMeshGroup>());
                var sb = new StringBuilder();
                int tables = 0, none = 0;
                using (NativeArray<Entity> all = humans.ToEntityArray(Allocator.Temp))
                {
                    foreach (Entity prefab in all)
                    {
                        OutfitEntry e = BuildOutfit(em, prefab);
                        m_Outfits[prefab] = e;
                        if (e.Table == null)
                        {
                            none++;
                            continue;
                        }
                        tables++;
                        sb.Append(tables == 1 ? "" : ", ").Append(e.Name).Append(' ').Append(e.Table.WarmCount).Append('/').Append(e.Table.Size)
                          .Append(e.Table.UsesReady ? $" ({e.Table.ReadyCount} ski-ready)" : $" ({e.Table.ReadyCount} ski-ready, too few: warm rule)");
                    }
                }
                Mod.Log.Info($"Riders [outfits]: {tables} human prefab(s) with a winter set, {none} without one; warm pool per prefab " +
                             $"(warm / Cold set, the ski-ready characters a rider wears: a hat, no suit trousers or shoes): {(tables > 0 ? sb.ToString() : "none")}; " +
                             FormattableString.Invariant($"{SkiWaitProbe.Ms(t0):F2} ms on the loading screen"));
            }
            catch (Exception e)
            {
                m_OutfitsBroken = true;
                Mod.Log.Error($"!!! Riders [outfits]: the table build threw: winter outfits off this load; riders keep their own clothes:\n{e}");
            }
        }

        // The game values are copied into static fields, so the drift compare is a run-time check. A const compare would raise CS0162.
        // Only a rebuild against a changed Game.dll can trip it.
        private static readonly uint[] s_GameMeshGroupFlags =
        {
            (uint)MeshGroupFlags.RequireCold, (uint)MeshGroupFlags.RequireWarm, (uint)MeshGroupFlags.RequireHome, (uint)MeshGroupFlags.RequireHomeless,
            (uint)MeshGroupFlags.RequireMotorcycle, (uint)MeshGroupFlags.ForbidMotorcycle, (uint)MeshGroupFlags.RequireFishing,
            (uint)MeshGroupFlags.ForbidFishing, (uint)MeshGroupFlags.RequireBicycle, (uint)MeshGroupFlags.ForbidBicycle,
        };
        private static readonly uint[] s_OurMeshGroupFlags =
        {
            SkiOutfitRules.RequireCold, SkiOutfitRules.RequireWarm, SkiOutfitRules.RequireHome, SkiOutfitRules.RequireHomeless,
            SkiOutfitRules.RequireMotorcycle, SkiOutfitRules.ForbidMotorcycle, SkiOutfitRules.RequireFishing,
            SkiOutfitRules.ForbidFishing, SkiOutfitRules.RequireBicycle, SkiOutfitRules.ForbidBicycle,
        };
        private static readonly uint s_GameMeshGroupReason = PseudoRandomSeed.kMeshGroup;
        private static readonly int[] s_GameBodyParts =
            { (int)CharacterProperties.BodyPart.Torso, (int)CharacterProperties.BodyPart.Legs, (int)CharacterProperties.BodyPart.Feet };
        private static readonly int[] s_OurBodyParts = { SkiOutfitRules.Torso, SkiOutfitRules.Legs, SkiOutfitRules.Feet };

        /// <summary>The first vanilla mirror of SkiOutfitRules that differs from the game's, else null.</summary>
        private static string MirrorDrift()
        {
            for (int i = 0; i < s_GameMeshGroupFlags.Length; i++)
                if (s_GameMeshGroupFlags[i] != s_OurMeshGroupFlags[i])
                    return "MeshGroupFlags";
            if (s_GameMeshGroupReason != SkiOutfitRules.MeshGroupReason)
                return "PseudoRandomSeed.kMeshGroup";
            for (int i = 0; i < s_GameBodyParts.Length; i++)
                if (s_GameBodyParts[i] != s_OurBodyParts[i])
                    return "CharacterProperties.BodyPart";
            return null;
        }

        private OutfitEntry BuildOutfit(EntityManager em, Entity prefab)
        {
            var entry = new OutfitEntry { Name = m_Prefabs.GetPrefabName(prefab) ?? $"{prefab.Index}:{prefab.Version}" };
            DynamicBuffer<SubMeshGroup> groups = em.GetBuffer<SubMeshGroup>(prefab, true);
            DynamicBuffer<CharacterElement> chars = em.GetBuffer<CharacterElement>(prefab, true);
            if (!em.HasBuffer<SubMesh>(prefab) || chars.Length != groups.Length)
                return entry;
            DynamicBuffer<SubMesh> meshes = em.GetBuffer<SubMesh>(prefab, true);
            int n = groups.Length;
            var sizes = new int[n];
            var flags = new uint[n];
            for (int i = 0; i < n; i++)
            {
                sizes[i] = groups[i].m_SubGroupCount;
                flags[i] = (uint)groups[i].m_Flags;
            }
            int target = SkiOutfitRules.TargetBlock(sizes, flags, SkiOutfitRules.RiderQuery(false));
            if (target < 0)
                return entry;
            int size = sizes[target];
            var parts = new List<IReadOnlyList<SkiOutfitRules.Part>>(size);
            var overlays = new List<IReadOnlyList<string>>(size);
            entry.Meshes = new List<string>(size);
            entry.Overlays = new List<string>(size);
            for (int c = 0; c < size; c++)
            {
                SubMeshGroup g = groups[target + c];
                var list = new List<SkiOutfitRules.Part>();
                Entity overlayMesh = Entity.Null;
                for (int j = g.m_SubMeshRange.x; j < g.m_SubMeshRange.y && j < meshes.Length; j++)
                {
                    Entity mesh = meshes[j].m_SubMesh;
                    int bodyParts = 0;
                    string name = null;
                    if (m_Prefabs.TryGetPrefab(mesh, out PrefabBase p) && p != null)
                    {
                        name = p.name;
                        if (p.TryGet(out CharacterProperties cp) && cp != null)
                            bodyParts = (int)cp.m_BodyParts;
                    }
                    list.Add(new SkiOutfitRules.Part(name ?? "?", bodyParts));
                    // vanilla's overlay list: the first mesh of the set that carries one (InitializeAnimatedSystem.cs:151-158)
                    if (overlayMesh == Entity.Null && em.HasBuffer<OverlayElement>(mesh))
                        overlayMesh = mesh;
                }
                var worn = new List<string>();
                if (overlayMesh != Entity.Null)
                {
                    DynamicBuffer<OverlayElement> ov = em.GetBuffer<OverlayElement>(overlayMesh, true);
                    BlendWeights w = chars[target + c].m_OverlayWeights;
                    AddOverlay(ov, w.m_Weight0, worn);
                    AddOverlay(ov, w.m_Weight1, worn);
                    AddOverlay(ov, w.m_Weight2, worn);
                    AddOverlay(ov, w.m_Weight3, worn);
                    AddOverlay(ov, w.m_Weight4, worn);
                    AddOverlay(ov, w.m_Weight5, worn);
                    AddOverlay(ov, w.m_Weight6, worn);
                    AddOverlay(ov, w.m_Weight7, worn);
                }
                parts.Add(list);
                overlays.Add(worn);
                var names = new StringBuilder();
                foreach (SkiOutfitRules.Part part in list)
                    names.Append(names.Length == 0 ? "" : " ").Append(part.Name);
                entry.Meshes.Add(names.ToString());
                entry.Overlays.Add(string.Join(" ", worn));
            }
            entry.Table = SkiOutfitRules.Build(sizes, flags, SkiOutfitRules.RiderQuery(false), parts, overlays);
            return entry;
        }

        private void AddOverlay(DynamicBuffer<OverlayElement> list, BlendWeight w, List<string> into)
        {
            if (w.m_Weight <= 0f || w.m_Index < 0 || w.m_Index >= list.Length)
                return;
            Entity o = list[w.m_Index].m_Overlay;
            into.Add(o != Entity.Null ? m_Prefabs.GetPrefabName(o) ?? "?" : "?");
        }

        // ================================================================ dress

        /// <summary>Board's dress: before the seat set (it adds Updated + BatchesUpdated), in season at the rider's lift.</summary>
        private void DressRider(Rider r)
        {
            m_DressBoard++;
            DressBody(r.Body, r.Citizen != Entity.Null ? r.Citizen : CitizenOfBody(r.Body), !SeasonClosedStation(r.Host), false);
        }

        /// <summary>An adoption's dress (a rider or skier that is ours already): BatchesUpdated added, so vanilla re-picks.</summary>
        private void DressAdopted(Entity body, Entity station)
        {
            m_DressAdopt++;
            DressBody(body, CitizenOfBody(body), !SeasonClosedStation(station), true);
        }

        // The adoptions of a load wait until the simulation has run DressWaitFrames: SkiLiftChargeSystem takes its first snapshot on its
        // first tick after the load (GameSimulation, every 4 frames, paused = never), and before it SeasonClosedStation reads false for
        // every lift (a summer save would dress its sightseers).
        private const uint DressWaitFrames = 16;
        private readonly List<Entity> m_DressQueue = new List<Entity>();
        private uint m_DressQueuedAt;

        /// <summary>A rider or skier adopted from the save: dressed once the season is known (DressAdoptedSoon).</summary>
        private void QueueDress(Entity body)
        {
            if (m_DressQueue.Count == 0)
                m_DressQueuedAt = m_Simulation.frameIndex;
            m_DressQueue.Add(body);
        }

        /// <summary>Every frame (cheap: an empty list): the queued adoptions, once the simulation ran DressWaitFrames since the first was
        /// queued. The station is read now: the rider's lift base, a skier's boot walk base, none for a skier on a run (in season).</summary>
        private void DressAdoptedSoon()
        {
            if (m_DressQueue.Count == 0 || m_Simulation.frameIndex - m_DressQueuedAt < DressWaitFrames)
                return;
            foreach (Entity body in m_DressQueue)
            {
                if (m_Riders.TryGetValue(body, out Rider r))
                    DressAdopted(body, r.Host);
                else if (m_OnCarrier.TryGetValue(body, out CarrierDay d))
                    DressAdopted(body, d.Base);
            }
            m_DressQueue.Clear();
        }

        private Entity CitizenOfBody(Entity body)
        {
            EntityManager em = EntityManager;
            return em.Exists(body) && em.TryGetComponent(body, out Game.Creatures.Resident res) ? res.m_Citizen : Entity.Null;
        }

        /// <summary>Writes the winter outfit (SkiOutfitRules.Decide) of one creature: Human.Cold and, when its seed gives no warm
        /// character, a PseudoRandomSeed that does. Never MeshGroup. <paramref name="tag"/>: add BatchesUpdated (the caller adds no
        /// update tag). Never throws: an exception switches the outfits off for the load with one line.</summary>
        private void DressBody(Entity body, Entity citizen, bool inSeason, bool tag)
        {
            if (!m_OutfitsOn || m_OutfitsBroken)
            {
                m_DressSkipped++;
                return;
            }
            if (!inSeason)
            {
                m_DressOffSeason++;
                return;
            }
            try
            {
                EntityManager em = EntityManager;
                if (!em.Exists(body) || !em.TryGetComponent(body, out Human human) || !em.TryGetComponent(body, out PseudoRandomSeed seed) ||
                    !em.TryGetComponent(body, out PrefabRef pr) || !m_Outfits.TryGetValue(pr.m_Prefab, out OutfitEntry entry) || entry.Table == null)
                {
                    m_DressNoTable++;
                    return;
                }
                bool cold = (human.m_Flags & HumanFlags.Cold) != 0;
                bool homeless = (human.m_Flags & HumanFlags.Homeless) != 0;
                SkiOutfitRules.Dress d = SkiOutfitRules.Decide(entry.Table, cold, seed.m_Seed, homeless, CitizenHash(citizen), out ushort newSeed,
                                                                out int character);
                switch (d)
                {
                    case SkiOutfitRules.Dress.Kept: m_DressKept++; return;
                    case SkiOutfitRules.Dress.NoWarm: m_DressNoWarm++; return;
                    case SkiOutfitRules.Dress.NoSeed: m_DressNoSeed++; return;
                }
                human.m_Flags |= HumanFlags.Cold;
                em.SetComponentData(body, human);
                if (d == SkiOutfitRules.Dress.Reseeded)
                {
                    em.SetComponentData(body, new PseudoRandomSeed(newSeed));
                    m_DressReseeded++;
                }
                else
                    m_DressColdOnly++;
                if (tag && !em.HasComponent<BatchesUpdated>(body))
                    em.AddComponent<BatchesUpdated>(body);
                if (!m_OutfitFirstLogged)
                {
                    m_OutfitFirstLogged = true;
                    LogAfterFrame($"Riders [outfits]: first skier dressed this load ({entry.Name}, character {character} of {entry.Table.Size}, " +
                                  $"{(d == SkiOutfitRules.Dress.Reseeded ? $"seed {seed.m_Seed} -> {newSeed}" : "its own seed, Cold set")}) at frame " +
                                  $"{m_Simulation.frameIndex}");
                }
            }
            catch (Exception e)
            {
                m_OutfitsBroken = true;
                LogAfterFrame($"!!! Riders [outfits]: EXCEPTION while dressing a skier: winter outfits off until the next load " +
                              $"(custody goes on):\n{e}");
            }
        }

        // ================================================================ dev

        /// <summary>Dev seam (bridge op outfits {on}): the winter outfits on / off for an A/B (memory only; a dressed creature keeps its
        /// outfit). Returns the new value.</summary>
        public bool DevOutfits(bool on)
        {
            m_OutfitsOn = on;
            Mod.Log.Info($"Riders [dev]: winter outfits {(on ? "ON" : "OFF")}");
            return on;
        }

        /// <summary>Dev read (bridge op outfits): the tables (per prefab the warm pool; with <paramref name="detail"/> every character of
        /// the winter set with its meshes, overlays, verdict and weight), the dress counters of this load, and the riders now: how many
        /// are Cold, how many wear a warm character by the rule, and for the drawn ones whether vanilla's MeshGroup pick equals the rule's
        /// prediction (the proof that the mirror of SetMeshGroupsJob holds).</summary>
        public string DevOutfitRead(bool detail)
        {
            EntityManager em = EntityManager;
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("{\"on\":").Append(m_OutfitsOn ? "true" : "false").Append(",\"broken\":").Append(m_OutfitsBroken ? "true" : "false");
            sb.Append(",\"tables\":[");
            bool first = true;
            foreach (KeyValuePair<Entity, OutfitEntry> kv in m_Outfits)
            {
                OutfitEntry e = kv.Value;
                sb.Append(first ? "" : ",");
                first = false;
                sb.Append("{\"prefab\":\"").Append(Esc(e.Name)).Append('"');
                if (e.Table == null)
                {
                    sb.Append(",\"winterSet\":false}");
                    continue;
                }
                SkiOutfitRules.Table t = e.Table;
                int rej = 0, torso = 0, legs = 0;
                for (int i = 0; i < t.Size; i++)
                {
                    if (t.Verdicts[i] == SkiOutfitRules.Verdict.Rejected) rej++;
                    else if (t.Verdicts[i] == SkiOutfitRules.Verdict.NoWarmTorso) torso++;
                    else if (t.Verdicts[i] == SkiOutfitRules.Verdict.NoLongLegs) legs++;
                }
                sb.Append(",\"winterSet\":true,\"blockStart\":").Append(t.Target).Append(",\"size\":").Append(t.Size).Append(",\"warm\":").Append(t.WarmCount)
                  .Append(",\"rejected\":").Append(rej).Append(",\"noWarmTop\":").Append(torso).Append(",\"noLongLegs\":").Append(legs)
                  .Append(",\"totalWeight\":").Append(t.TotalWeight).Append(",\"ready\":").Append(t.ReadyCount)
                  .Append(",\"usesReady\":").Append(t.UsesReady ? "true" : "false");
                if (detail)
                {
                    sb.Append(",\"characters\":[");
                    for (int i = 0; i < t.Size; i++)
                    {
                        sb.Append(i == 0 ? "" : ",").Append("{\"i\":").Append(i).Append(",\"verdict\":\"").Append(t.Verdicts[i]).Append("\",\"why\":\"")
                          .Append(Esc(t.Why[i])).Append("\",\"weight\":").Append(t.Weights[i]).Append(",\"ready\":").Append(t.IsReady(i) ? "true" : "false").Append(",\"meshes\":\"").Append(Esc(e.Meshes[i]))
                          .Append("\",\"overlays\":\"").Append(Esc(e.Overlays[i])).Append("\"}");
                    }
                    sb.Append(']');
                }
                sb.Append('}');
            }
            sb.Append("],\"dress\":{\"reseeded\":").Append(m_DressReseeded).Append(",\"coldOnly\":").Append(m_DressColdOnly).Append(",\"kept\":").Append(m_DressKept)
              .Append(",\"noWarm\":").Append(m_DressNoWarm).Append(",\"noSeed\":").Append(m_DressNoSeed).Append(",\"noTable\":").Append(m_DressNoTable)
              .Append(",\"offSeason\":").Append(m_DressOffSeason).Append(",\"skipped\":").Append(m_DressSkipped)
              .Append(",\"atBoard\":").Append(m_DressBoard).Append(",\"atAdoption\":").Append(m_DressAdopt).Append('}');

            // the riders now: the table's riders and the skiers on ski carriers (runs, boot walks)
            int total = 0, human = 0, cold = 0, warm = 0, ready = 0, inSeason = 0, drawn = 0, match = 0, mismatch = 0;
            var misses = new StringBuilder();
            var bodies = new List<(Entity body, Entity station)>();
            foreach (Rider r in m_Riders.Values)
                bodies.Add((r.Body, r.Host));
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                bodies.Add((kv.Key, kv.Value.Base));
            foreach ((Entity body, Entity station) in bodies)
            {
                if (!em.Exists(body) || em.HasComponent<Deleted>(body))
                    continue;
                total++;
                bool season = !SeasonClosedStation(station);
                if (season)
                    inSeason++;
                if (!em.TryGetComponent(body, out Human h) || !em.TryGetComponent(body, out PseudoRandomSeed s) || !em.TryGetComponent(body, out PrefabRef pr))
                    continue;
                human++;
                bool isCold = (h.m_Flags & HumanFlags.Cold) != 0;
                if (isCold)
                    cold++;
                if (!m_Outfits.TryGetValue(pr.m_Prefab, out OutfitEntry e) || e.Table == null || !isCold)
                    continue;
                uint query = SkiOutfitRules.RiderQuery((h.m_Flags & HumanFlags.Homeless) != 0);
                int predicted = SkiOutfitRules.CharacterOf(e.Table, s.m_Seed, query);
                if (e.Table.IsWarm(predicted))
                    warm++;
                if (e.Table.IsDressed(predicted))
                    ready++;   // the pick the dress rule wants (ski-ready, or warm on a warm-rule table)
                if (em.HasComponent<Unspawned>(body) || !em.HasBuffer<MeshGroup>(body))
                    continue;
                DynamicBuffer<MeshGroup> groups = em.GetBuffer<MeshGroup>(body, true);
                int drawnChar = -1;
                for (int k = 0; k < groups.Length; k++)
                {
                    int g = groups[k].m_SubMeshGroup;
                    if (g >= e.Table.Target && g < e.Table.Target + e.Table.Size)
                        drawnChar = g - e.Table.Target;
                }
                drawn++;
                if (drawnChar == predicted)
                    match++;
                else
                {
                    mismatch++;
                    if (mismatch <= 10)
                        misses.Append(mismatch == 1 ? "" : ",").Append("{\"body\":\"").Append(body.Index).Append(':').Append(body.Version)
                              .Append("\",\"prefab\":\"").Append(Esc(e.Name)).Append("\",\"predicted\":").Append(predicted).Append(",\"drawn\":").Append(drawnChar)
                              .Append(",\"seed\":").Append(s.m_Seed).Append('}');
                }
            }
            sb.Append(",\"riders\":{\"total\":").Append(total).Append(",\"human\":").Append(human).Append(",\"inSeason\":").Append(inSeason)
              .Append(",\"cold\":").Append(cold).Append(",\"warmPick\":").Append(warm)
              .Append(",\"coldShare\":").Append((human > 0 ? (double)cold / human : 0.0).ToString("F3", inv))
              .Append(",\"warmShare\":").Append((human > 0 ? (double)warm / human : 0.0).ToString("F3", inv))
              .Append(",\"dressedPick\":").Append(ready)
              .Append(",\"dressedShare\":").Append((human > 0 ? (double)ready / human : 0.0).ToString("F3", inv))
              .Append(",\"drawn\":").Append(drawn).Append(",\"drawnMatch\":").Append(match).Append(",\"drawnMismatch\":").Append(mismatch)
              .Append("},\"mismatches\":[").Append(misses).Append("]}");
            return sb.ToString();
        }

        private static string Esc(string s) => s == null ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
