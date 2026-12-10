// SkiCarrierSystem.PlayWarm (r84, the r82 check): the load, run graph and top handoff paths' call tree is compiled on a worker thread at
// the first Game-mode preload, once per process (SkiWarmUp, the T349 pattern of SkiRiderSystem.LunchWarm.cs and RouteWarm.cs), so their
// first use does not pay Mono's first-use compile on a game frame.
// Why (logs of r80 and r82, docs research field 2026-12-10):
//   - the first top handoff of the process: "Riders [cost] spike 9.97 ms: ... proximity 9.85" (r82, 3 skiers) and 9.11 (r80, 1 skier), each
//     on the frame the first skier of the process left a lift top ("Skiers [spread]: today 3 rides by 3 skiers ... 1352 us max" right
//     after). Later handoff frames: proximity 0.11-0.29 ms. One skier or three cost the same: a per-process cost, not a per-skier one.
//   - the first graph build of the process: "first build of the load; 0 spines, 0 lifts: 1.53 ms geometry + 2.59 ms open pass" (ON1) with
//     nothing to build; the same build took 0.00 + 0.23 ms at the next load of the process.
//   - the first adoption with skiers in the process (the noon reload, after an ON1 load that adopted none) ran in the 38.40 ms frame.
// Roots: PlayWarmMethods (SkiCarrierSystem, every partial file) and the pure rules the paths call. Nothing runs, nothing is written: only
// code is compiled. One "Skiers [play warm]" line at the first top handoff of the process, with "ready" yes / no at the first adoption and
// at the first top handoff.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public partial class SkiCarrierSystem
    {
        private static bool s_PlayWarmStarted, s_PlayWarmLogged;
        private static string s_PlayWarmAtAdopt, s_PlayWarmAtHandoff;
        private static volatile bool s_PlayWarmDone;
        private static volatile string s_PlayWarmText;

        /// <summary>The roots in SkiCarrierSystem (their callees follow): the load (prefab, spines, graph, adoption), the per-frame events and
        /// the top handoff with its picks (LiftBatch SRC84 keeps every name declared).</summary>
        internal static readonly string[] PlayWarmMethods =
        {
            // the load
            "SetUpPrefab", "ResolveGear", "FindGear", "LiveGearArchetype", "SyncSpines", "BuildOneRun", "AddSpine", "Repack", "Reproject",
            "RelistSpines", "UpdateGraph", "BuildGeometry", "OpenPass", "CollectLifts", "PublishTopBlocked", "LogGraph", "MaybeLogLiftFeed",
            "Adopt", "BeginAdopt", "AdoptStep", "AdoptOne", "AdoptWalker", "AdoptTransfer", "AdoptSkill", "CreateGear", "CreatePoles", "CreateGearOf",
            // every frame with skiers
            "HandleEvents", "Schedule", "SampleTraffic", "PushTraffic", "ApplyPractice",
            // the top handoff
            "OnTopHandoff", "CandidatesAt", "TopReachAt", "StartsAtTop", "CountAtTop", "TryPatrolHandoff", "NoteRide", "SkillOf", "PartyNumbers",
            "GatherTransfers", "RouteWeights", "TransferWeights", "TopLiftFactors", "TryPartyPick", "NotePartyPick", "StartTransfer",
            "CreateCarrier", "NoteRun", "NoteTopPick", "NoteDaySkier",
        };

        /// <summary>The pure rules of these paths (every method).</summary>
        private static readonly Type[] PlayWarmTypes =
        {
            typeof(SkiRunGraphRules), typeof(SkiCarrierRules), typeof(SpineNearest), typeof(SkiAbilityRules), typeof(UniformSpine),
        };

        /// <summary>The closed collections the paths keep (every method, private ones included).</summary>
        private static readonly Type[] PlayWarmCollections =
        {
            typeof(Dictionary<Entity, Entity>), typeof(Dictionary<Entity, List<Candidate>>), typeof(Dictionary<int, Spine>),
            typeof(Dictionary<Entity, RunEntry>), typeof(List<Candidate>), typeof(List<Spine>), typeof(List<Entity>), typeof(List<RunEntry>),
        };

        /// <summary>Once per process, at the first Game-mode preload (the loading screen): the walk on a worker thread.</summary>
        private static void StartPlayWarm()
        {
            if (s_PlayWarmStarted)
                return;
            s_PlayWarmStarted = true;
            Task.Run(() =>
            {
                try
                {
                    s_PlayWarmText = SkiWarmUp.Run(PlayWarmTypes, PlayWarmRoots()).Text();
                }
                catch (Exception e)
                {
                    s_PlayWarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first use pays its first-use cost)";
                }
                s_PlayWarmDone = true;
            });
        }

        private static IEnumerable<MethodBase> PlayWarmRoots()
        {
            var list = new List<MethodBase>();
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var wanted = new HashSet<string>(PlayWarmMethods);
            foreach (MethodInfo m in typeof(SkiCarrierSystem).GetMethods(own))
                if (wanted.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters)
                    list.Add(m);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (Type c in PlayWarmCollections)
            {
                foreach (MethodInfo m in c.GetMethods(all))
                    list.Add(m);
                foreach (ConstructorInfo k in c.GetConstructors(all))
                    list.Add(k);
            }
            return list;
        }

        private static string PlayWarmState() => s_PlayWarmDone ? "ready" : "NOT ready (it paid part of the first-use compile)";

        /// <summary>At the first adoption of the process (BeginAdopt): was the walk done.</summary>
        private static void NotePlayWarmAtAdopt()
        {
            if (s_PlayWarmAtAdopt == null)
                s_PlayWarmAtAdopt = PlayWarmState();
        }

        /// <summary>At the first top handoff of the process (OnTopHandoff): was the walk done.</summary>
        private static void NotePlayWarmAtHandoff()
        {
            if (s_PlayWarmAtHandoff == null)
                s_PlayWarmAtHandoff = PlayWarmState();
        }

        /// <summary>The warm line, once per process, after the frame's timer (OnUpdate's end; PIPELINE: no log line in a timed region), once
        /// the first top handoff noted its state.</summary>
        private static void FlushPlayWarmLine()
        {
            if (s_PlayWarmAtHandoff == null || s_PlayWarmLogged)
                return;
            s_PlayWarmLogged = true;
            Mod.Log.Info($"Skiers [play warm]: the load, run graph and top handoff paths' call tree: {(s_PlayWarmDone ? s_PlayWarmText ?? "done" : "still compiling")}; " +
                         $"at the first adoption {s_PlayWarmAtAdopt ?? "no adoption yet"}; at the first top handoff {s_PlayWarmAtHandoff}");
        }
    }
}
