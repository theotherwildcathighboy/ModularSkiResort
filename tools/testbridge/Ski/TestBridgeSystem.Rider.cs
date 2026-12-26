// L1 dev op on the PRODUCTION custody API (SkiRiderSystem, reflection: the bridge does not reference the mod). Dev bridge code, never player
// code. Riders come from the seat op's pickers (lone walkers near `at`, then residents spawned for citizens inside buildings).
// Op {op:"rider", action:...}:
//   seat    {n, on:"chairs" (default) | "line", rideOn (true: never unload at the top), claim (true: Leisure + Target = the nearest lodge of
//           ours, the way a claimed skier travels), at:[x, z]}: SeatOnCarrier over every riding carrier, or SeatInLine at each base station.
//   dayline {lift: "index[:version]" of a base station (as rider day and skier graph print it) | i: index into rider day, n (8), at, hours (6)}
//           (wave 4, T317 tests): n DAY riders into that one lift's line, never ride-on: each walker or spawned resident is claimed (Leisure
//           TravelPurpose, Target = the nearest lodge of ours, a Leisure component aimed at it ending in `hours` game hours when the citizen
//           has none), then SkiRiderSystem.DevSeatDayInLine takes it in as the arrival intercept takes a day skier. They ride up, ski or
//           transfer at the top, and lap: a transfer test no longer depends on where the city's skiers go.
//   groupline {lift | i (as dayline), n (3) families, minSize (3) members, at, radius (800), hours (6)}: n walking families (a
//           group leader with at least minSize - 1 resident followers, nearest `at` first) into that lift's line as parties: each member is
//           claimed as dayline claims a rider, then SkiRiderSystem.DevSeatPartyInLine dissolves the group and seats every member at once.
//   parties {on (true)}: SkiRiderSystem.DevParties: off = the arrival intercept passes families over as before T335 (the A/B baseline).
//           `rider read` and `rider day` carry the party counters; `skier read` carries "party" (top picks, decisions, home waits).
//   read   SkiRiderSystem.DevRead + orphaned EngagedInActivity + other cart riders + the heal's last line.
//   follow  {radius (150)}: the drawn follow error of riders near the camera: rider InterpolatedTransform vs vehicle InterpolatedTransform
//           x Relative (both from the last Rendering pass: this op runs at UIUpdate, before Rendering).
//   vanish  {n (1)}: Deleted on the citizens of n riders, next frame (HouseholdAndCitizenRemoveSystem then deletes the creature, the game's path).
//   leisure checks every custody rider's citizen: TravelPurpose Leisure and the creature's Target a building of ours (save / load assert).
//   release releases every rider of ours through SkiRiderSystem.Release.
//   hold    {on (true)}: SkiRiderSystem.DevHold: the loop with the most chair riders reads as held (no power or closed) in its PowerPass;
//           the riders are released after the power debounce. on:false clears it.
//   lunch   {mode (0)}: SkiRiderSystem.DevLunch: 0 = the lunch break follows its Option, 1 = forced on, 2 = forced off (kept
//           for the session). Replies the lunch read.
//   lunchread SkiRiderSystem.DevLunchRead: the switch, the counters, the memos, the ends due, and per lodge its links, our lunchers, the
//           present ones, lunches today and the seats the lunch job read.
//   lunchseats: SkiRiderSystem.DevLunchSeats: per lodge its deck seats, props, seats a town visitor can reach, our lunchers
//           seated now (drawn / notDrawn by the renderer) / inside now / walking in, seats held for families, lunches today,
//           maxDrawnGapM (a drawn luncher's InterpolatedTransform vs its seat), anchorGapM / anchorBoundsGapM (the kind-7 anchor's
//           InterpolatedTransform and culling bounds center vs its Transform), maxStaleSeatM + seatsGone (live prop pose vs the cached
//           seat); plus the deck counters (deckSat, deckFull, deckNoPose, deckStale, deckReposed, deckForcedHides, ...).
//   lunchlinks: every station's lunch links with the mod's distM, the plan distance and the in-reach set (TestBridgeSystem.LunchLinks.cs).
//   lunchthrow {site}: SkiRiderSystem.DevLunchThrow (critique H2): that lunch site throws once (sites: DevThrowSites; empty = disarm). After decide /
//           end / release: one guest out, lunchFailed false. After the others: lunchFailed true.
//   fault {site, times}: SkiRiderSystem.DevFault: that guarded place throws (sites: DevFaultSites; none = disarm and read).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Rendering;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object m_RiderSystem;
        private Type m_RiderType;

        private object RiderSystem()
        {
            if (m_RiderSystem != null)
                return m_RiderSystem;
            m_RiderType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiRiderSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiRiderSystem is not loaded (the mod is older than 1.1 L1)");
            m_RiderSystem = World.GetExistingSystemManaged(m_RiderType) ?? throw new InvalidOperationException("SkiRiderSystem is not registered");
            return m_RiderSystem;
        }

        /// <summary>Calls a public method of SkiRiderSystem. The system (and m_RiderType) is resolved FIRST: the skier op reads riders
        /// without a rider op before it, and the old receiver expression read m_RiderType while it was still null (T339 item 5: the
        /// NullReference on the first skier read of a process).</summary>
        private object RiderCall(string method, params object[] args)
        {
            object system = RiderSystem();
            MethodInfo m = m_RiderType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException($"SkiRiderSystem has no public method {method} (the mod is older than this bridge)");
            return m.Invoke(system, args);
        }

        private JObject RiderCommand(JObject args)
        {
            RiderSystem();
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "seat": return RiderSeat(args);
                case "dayline": return RiderDayLine(args);
                case "groupline": return RiderGroupLine(args);
                case "parties":
                    return new JObject { ["parties"] = (bool)RiderCall("DevParties", (bool?)args["on"] ?? true), ["frame"] = m_Simulation.frameIndex };
                case "read": return RiderRead();
                case "partylist": return RiderPartyList();   // every family in custody (TestBridgeSystem.Summer.cs)
                case "follow": return RiderFollow(args);
                case "vanish": return RiderVanish(args);
                case "leisure": return RiderLeisure();
                case "release": return RiderReleaseAll();
                case "watch": return RiderWatch(args);
                case "watchread": return RiderWatchRead();
                case "probe": return RiderProbe(args);
                case "control": return RiderControl(args);
                case "trace":
                    return new JObject { ["trace"] = (bool)RiderCall("DevTrace", (bool?)args["on"] ?? true), ["frame"] = m_Simulation.frameIndex };
                case "traceread": return RiderTraceRead();
                case "dayparts":
                    return new JObject { ["dayOff"] = (int)RiderCall("DevDayParts", (int?)args["mask"] ?? 0), ["frame"] = m_Simulation.frameIndex };
                case "groupguard":
                    return new JObject { ["groupGuard"] = (bool)RiderCall("DevGroupGuard", (bool?)args["on"] ?? true), ["frame"] = m_Simulation.frameIndex };
                case "resetpath":
                    return new JObject { ["resetPath"] = (bool)RiderCall("DevResetPath", (bool?)args["on"] ?? true), ["frame"] = m_Simulation.frameIndex };
                case "hold":
                    {
                        Entity b = (Entity)RiderCall("DevHold", (bool?)args["on"] ?? true);
                        return new JObject { ["holdBase"] = EntityId(b), ["frame"] = m_Simulation.frameIndex };
                    }
                case "lunch":
                    // The lunch break seam: mode 0 follows the Option, 1 forces it on, 2 off (kept for the session); returns lunchread
                    return new JObject { ["lunch"] = JObject.Parse((string)RiderCall("DevLunch", (int?)args["mode"] ?? 0)), ["frame"] = m_Simulation.frameIndex };
                case "lunchthrow":
                    // 1.1 T351a (critique H2): the throw seam at a named lunch site; the lunch break must turn off and custody stay on
                    return new JObject { ["lunch"] = JObject.Parse((string)RiderCall("DevLunchThrow", (string)args["site"] ?? "")), ["frame"] = m_Simulation.frameIndex };
                case "fault":
                    // The next `times` passes through a guarded place throw (DevFault); no site = the read
                    return new JObject { ["fault"] = JObject.Parse((string)RiderCall("DevFault", (string)args["site"] ?? "", (int?)args["times"] ?? 1)), ["frame"] = m_Simulation.frameIndex };
                case "lunchseats":
                    // The visible deck lunch per lodge (seats, seated, inside, walking in) and the deck counters (DevLunchSeats)
                    return new JObject { ["lunchSeats"] = JObject.Parse((string)RiderCall("DevLunchSeats")), ["frame"] = m_Simulation.frameIndex };
                case "lunchlinks": return RiderLunchLinks();   // every station's lunch links with their meters (TestBridgeSystem.LunchLinks.cs)
                case "lunchread":
                    // The lunch state: links, per lodge seats / ours / present / lunches today, the counters (DevLunchRead)
                    return new JObject { ["lunch"] = JObject.Parse((string)RiderCall("DevLunchRead")), ["frame"] = m_Simulation.frameIndex };
                case "day":
                    // 1.1 L2: per base station its service (Open / Closing / Closed) and the day counts (line, carriers, on the way)
                    return new JObject { ["lifts"] = JArray.Parse((string)RiderCall("DevDay")), ["frame"] = m_Simulation.frameIndex };
                case "close":
                case "open":
                    {
                        // 1.1 L2: Close lift / Open lift through the player's request queue on base station i of DevBaseStations (default 0)
                        var bases = (List<Entity>)RiderCall("DevBaseStations");
                        int i = (int?)args["i"] ?? 0;
                        if (i < 0 || i >= bases.Count)
                            throw new ArgumentException($"rider {action}: i {i} out of range ({bases.Count} base stations)");
                        RiderCall(action == "close" ? "RequestClose" : "RequestOpen", bases[i]);
                        return new JObject { ["base"] = EntityId(bases[i]), ["action"] = action, ["frame"] = m_Simulation.frameIndex };
                    }
                default: throw new ArgumentException($"rider: unknown action '{action}' (seat, dayline, groupline, parties, read, follow, vanish, leisure, release, hold, watch, watchread, probe, resetpath, control, trace, traceread, groupguard, dayparts, lunch, lunchread, lunchseats, lunchlinks, lunchthrow, fault, day, close, open)");
            }
        }

        private JObject RiderSeat(JObject args)
        {
            int n = (int?)args["n"] ?? throw new ArgumentException("rider seat: n");
            string on = (string)args["on"] ?? "chairs";
            bool rideOn = (bool?)args["rideOn"] ?? true;
            bool claim = (bool?)args["claim"] ?? true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float2 near = args["at"] is JArray a ? new float2((float)a[0], (float)a[1]) : float2.zero;
            List<Entity> riders = SeatPickWalkers(near, n);
            int walkers = riders.Count;
            riders.AddRange(SeatSpawnResidents(n - walkers));
            var carriers = (List<Entity>)RiderCall("DevCarriers");
            var bases = (List<Entity>)RiderCall("DevBaseStations");
            Entity lodge = claim ? RiderNearestLodge(near) : Entity.Null;
            int seated = 0, refused = 0, ci = 0;
            foreach (Entity c in riders)
            {
                if (claim && lodge != Entity.Null)
                    RiderClaim(c, lodge);
                bool ok = false;
                if (on == "line")
                {
                    if (bases.Count > 0)
                        ok = (bool)RiderCall("SeatInLine", c, bases[seated % bases.Count], rideOn);
                }
                else
                {
                    for (int tries = 0; tries < carriers.Count && !ok; tries++, ci++)
                        ok = (bool)RiderCall("SeatOnCarrier", c, carriers[ci % carriers.Count], rideOn);
                }
                if (ok) seated++; else refused++;
            }
            Mod.Log.Info($"RiderOp seated {seated} ({on}), refused {refused}, {walkers} walkers, {riders.Count - walkers} spawned in {watch.ElapsedMilliseconds} ms at frame {m_Simulation.frameIndex}");
            return new JObject { ["seated"] = seated, ["refused"] = refused, ["walkers"] = walkers, ["spawned"] = riders.Count - walkers, ["ms"] = watch.ElapsedMilliseconds,
                ["lodge"] = EntityId(lodge), ["carriers"] = carriers.Count, ["bases"] = bases.Count };
        }

        /// <summary>rider dayline (header): n day riders into one base station's line.</summary>
        private JObject RiderDayLine(JObject args)
        {
            int n = (int?)args["n"] ?? 8;
            float hours = (float?)args["hours"] ?? 6f;
            Entity station = RiderBaseArg(args, "dayline");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float2 basePos = EntityManager.GetComponentData<OTransform>(station).m_Position.xz;
            float2 near = args["at"] is JArray a ? new float2((float)a[0], (float)a[1]) : basePos;
            Entity lodge = RiderNearestLodge(near);
            if (lodge == Entity.Null)
                throw new InvalidOperationException("rider dayline: no lodge of ours (a day rider needs one: its Target and Leisure aim at it)");
            List<Entity> riders = SeatPickWalkers(near, n);
            int walkers = riders.Count;
            riders.AddRange(SeatSpawnResidents(n - walkers));
            uint now = m_Simulation.frameIndex;
            uint until = RiderUntil(now, hours);
            int seated = 0, refused = 0, leisureAdded = 0;
            foreach (Entity c in riders)
            {
                if (RiderClaimDay(c, lodge, until))
                    leisureAdded++;
                if ((bool)RiderCall("DevSeatDayInLine", c, station)) seated++; else refused++;
            }
            Mod.Log.Info($"RiderOp dayline: {seated} day riders into the line of base {EntityId(station)}, refused {refused}, {walkers} walkers, " +
                         $"{riders.Count - walkers} spawned, lodge {EntityId(lodge)}, {leisureAdded} Leisure added, in {watch.ElapsedMilliseconds} ms at frame {now}");
            return new JObject { ["base"] = EntityId(station), ["seated"] = seated, ["refused"] = refused, ["walkers"] = walkers,
                ["spawned"] = riders.Count - walkers, ["lodge"] = EntityId(lodge), ["leisureAdded"] = leisureAdded, ["until"] = until,
                ["ms"] = watch.ElapsedMilliseconds, ["frame"] = now };
        }

        /// <summary>rider groupline (header): n walking families into one base station's line as parties.</summary>
        private JObject RiderGroupLine(JObject args)
        {
            int n = (int?)args["n"] ?? 3;
            int minSize = math.max(2, (int?)args["minSize"] ?? 3);
            float radius = (float?)args["radius"] ?? 800f;
            float hours = (float?)args["hours"] ?? 6f;
            Entity station = RiderBaseArg(args, "groupline");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float2 basePos = EntityManager.GetComponentData<OTransform>(station).m_Position.xz;
            float2 near = args["at"] is JArray a ? new float2((float)a[0], (float)a[1]) : basePos;
            Entity lodge = RiderNearestLodge(near);
            if (lodge == Entity.Null)
                throw new InvalidOperationException("rider groupline: no lodge of ours (a party member needs one: its Target and Leisure aim at it)");
            EntityManager em = EntityManager;
            EntityQuery q = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<GroupCreature>(), ComponentType.ReadOnly<Human>(),
                    ComponentType.ReadOnly<InterpolatedTransform>() },
                None = new[] { ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.ReadOnly<GroupMember>(), ComponentType.ReadOnly<Unspawned>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
            });
            var found = new List<(float d, Entity leader, List<Entity> members)>();
            int groups = 0;
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    DynamicBuffer<GroupCreature> followers = em.GetBuffer<GroupCreature>(e, true);
                    if (followers.Length == 0)
                        continue;
                    groups++;
                    float d = math.distance(em.GetComponentData<InterpolatedTransform>(e).m_Position.xz, near);
                    if (d > radius)
                        continue;
                    var members = new List<Entity> { e };
                    bool ok = true;
                    for (int i = 0; i < followers.Length && ok; i++)
                    {
                        Entity f = followers[i].m_Creature;
                        if (!em.Exists(f) || em.HasComponent<Deleted>(f))
                            ok = false;
                        else if (em.HasComponent<Game.Creatures.Resident>(f))
                            members.Add(f);
                        else
                            ok = false;   // a pet walks with it: the intercept refuses that group (owner call: pets stay out)
                    }
                    if (ok && members.Count >= minSize)
                        found.Add((d, e, members));
                }
            }
            found.Sort((x, y) => x.d.CompareTo(y.d));
            uint now = m_Simulation.frameIndex;
            uint until = RiderUntil(now, hours);
            int parties = 0, seated = 0, refused = 0, leisureAdded = 0;
            var picked = new JArray();
            foreach (var g in found.Take(n))
            {
                foreach (Entity m in g.members)
                    if (RiderClaimDay(m, lodge, until))
                        leisureAdded++;
                int s = (int)RiderCall("DevSeatPartyInLine", g.leader, station);
                if (s > 0) { parties++; seated += s; } else refused++;
                picked.Add(new JObject { ["leader"] = EntityId(g.leader), ["size"] = g.members.Count, ["seated"] = s, ["distance"] = Math.Round(g.d, 1) });
            }
            Mod.Log.Info($"RiderOp groupline: {parties} parties ({seated} members) into the line of base {EntityId(station)}, refused {refused}, " +
                         $"{found.Count} families of {minSize}+ within {radius} m ({groups} walking groups), lodge {EntityId(lodge)}, " +
                         $"{leisureAdded} Leisure added, in {watch.ElapsedMilliseconds} ms at frame {now}");
            return new JObject { ["base"] = EntityId(station), ["parties"] = parties, ["seated"] = seated, ["refused"] = refused,
                ["families"] = found.Count, ["walkingGroups"] = groups, ["picked"] = picked, ["lodge"] = EntityId(lodge),
                ["leisureAdded"] = leisureAdded, ["until"] = until, ["ms"] = watch.ElapsedMilliseconds, ["frame"] = now };
        }

        /// <summary>The base station a line op names: lift "index[:version]" (as rider day and skier graph print it) or i into DevBaseStations.</summary>
        private Entity RiderBaseArg(JObject args, string op)
        {
            var bases = (List<Entity>)RiderCall("DevBaseStations");
            if (args["lift"] != null)
            {
                string[] id = ((string)args["lift"]).Split(':');
                int index = int.Parse(id[0]);
                Entity station = bases.FirstOrDefault(b => b.Index == index && (id.Length < 2 || b.Version == int.Parse(id[1])));
                if (station == Entity.Null)
                    throw new ArgumentException($"rider {op}: no base station {args["lift"]} among {bases.Count} ({string.Join(", ", bases.Select(EntityId))})");
                return station;
            }
            int i = (int?)args["i"] ?? throw new ArgumentException($"rider {op}: lift (a base station id) or i");
            if (i < 0 || i >= bases.Count)
                throw new ArgumentException($"rider {op}: i {i} out of range ({bases.Count} base stations)");
            return bases[i];
        }

        /// <summary>The frame `hours` game hours after <paramref name="now"/>.</summary>
        private static uint RiderUntil(uint now, float hours) =>
            now + (uint)math.max(1f, hours * 262144f / 24f);   // TimeSystem.kTicksPerDay (Game.Simulation/TimeSystem.cs:18) frames per game day

        /// <summary>A day rider's claim: RiderClaim, and a Leisure aimed at the lodge (added ending at <paramref name="until"/> when the
        /// citizen has none). True when a Leisure was added.</summary>
        private bool RiderClaimDay(Entity creature, Entity lodge, uint until)
        {
            EntityManager em = EntityManager;
            RiderClaim(creature, lodge);
            Entity z = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            if (z == Entity.Null || !em.Exists(z))
                return false;
            if (!em.HasComponent<Leisure>(z))
            {
                em.AddComponentData(z, new Leisure { m_TargetAgent = lodge, m_LastPossibleFrame = until, m_LastPossibleFrameSkippingWork = until });
                return true;
            }
            Leisure l = em.GetComponentData<Leisure>(z);
            l.m_TargetAgent = lodge;
            em.SetComponentData(z, l);
            return false;
        }

        private Entity RiderNearestLodge(float2 near)
        {
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<OTransform>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
                foreach (Entity b in all)
                {
                    string name = PrefabNameOf(b) ?? "";
                    if (!name.StartsWith("Ski") || !name.Contains("Lodge"))
                        continue;
                    float d = math.distance(EntityManager.GetComponentData<OTransform>(b).m_Position.xz, near);
                    if (d < bestD) { bestD = d; best = b; }
                }
            return best;
        }

        /// <summary>A claimed skier's trip: the citizen's TravelPurpose Leisure, the creature's Target the lodge.</summary>
        private void RiderClaim(Entity creature, Entity lodge)
        {
            EntityManager em = EntityManager;
            Entity z = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            if (z != Entity.Null && em.Exists(z))
                SeatSet(z, new TravelPurpose { m_Purpose = Game.Citizens.Purpose.Leisure });
            SeatSet(creature, new Target { m_Target = lodge });
        }

        private JObject RiderRead()
        {
            JObject r = JObject.Parse((string)RiderCall("DevRead"));
            r["orphans"] = HookOrphans(out int engaged);
            r["engaged"] = engaged;
            SeatScan(out int foreign);
            r["otherCartRiders"] = foreign;
            Type heal = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiCustodyHeal")).FirstOrDefault(t => t != null);
            r["healLine"] = (string)heal?.GetProperty("LastLine", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
            r["frame"] = m_Simulation.frameIndex;
            return r;
        }

        private JObject RiderFollow(JObject args)
        {
            float radius = (float?)args["radius"] ?? 150f;
            EntityManager em = EntityManager;
            float3 cam = UnityEngine.Camera.main != null ? (float3)UnityEngine.Camera.main.transform.position : float3.zero;
            var riders = SeatScan(out int _);
            var errors = new List<float>();
            foreach (var r in riders)
            {
                Entity c = r.creature, v = r.vehicle;
                if (!em.HasComponent<InterpolatedTransform>(c) || !em.HasComponent<InterpolatedTransform>(v) || !em.HasComponent<Relative>(c))
                    continue;
                InterpolatedTransform ic = em.GetComponentData<InterpolatedTransform>(c);
                // Only riders drawn now: RelativeObjectSystem composes a rider only while it is NearCamera (RelativeObjectSystem.cs:145),
                // so a culled rider keeps a stale InterpolatedTransform that nobody sees. Filter on culling, not on that stale position.
                if (!em.HasComponent<CullingInfo>(c) || em.GetComponentData<CullingInfo>(c).m_CullingIndex == 0)
                    continue;
                if (math.distance(em.GetComponentData<InterpolatedTransform>(v).m_Position, cam) > radius)
                    continue;
                OTransform composed = ObjectUtils.LocalToWorld(em.GetComponentData<InterpolatedTransform>(v).ToTransform(), em.GetComponentData<Relative>(c).ToTransform());
                errors.Add(math.distance(ic.m_Position, composed.m_Position));
            }
            errors.Sort();
            return new JObject
            {
                ["near"] = errors.Count, ["riders"] = riders.Count, ["mean"] = errors.Count > 0 ? errors.Average() : 0f,
                ["p95"] = errors.Count > 0 ? errors[Math.Min(errors.Count - 1, (int)(errors.Count * 0.95f))] : 0f,
                ["max"] = errors.Count > 0 ? errors[errors.Count - 1] : 0f, ["cam"] = new JArray(cam.x, cam.y, cam.z), ["frame"] = m_Simulation.frameIndex,
            };
        }

        private JObject RiderVanish(JObject args)
        {
            int n = (int?)args["n"] ?? 1;
            EntityManager em = EntityManager;
            var done = new JArray();
            foreach (var r in SeatScan(out int _).Take(n))
            {
                Entity z = em.GetComponentData<Game.Creatures.Resident>(r.creature).m_Citizen;
                if (z == Entity.Null || !em.Exists(z) || em.HasComponent<Deleted>(z))
                    continue;
                if (!DeleteNextFrame(z))
                    continue;
                done.Add($"{EntityId(r.creature)} citizen {EntityId(z)} on {r.name}");
            }
            Mod.Log.Info($"RiderOp vanish: {done.Count} citizens queued for deletion at frame {m_Simulation.frameIndex}");
            return new JObject { ["deleted"] = done.Count, ["which"] = done };
        }

        private JObject RiderLeisure()
        {
            EntityManager em = EntityManager;
            int total = 0, leisure = 0, target = 0;
            var bad = new JArray();
            foreach (var r in SeatScan(out int _))
            {
                total++;
                Entity z = em.GetComponentData<Game.Creatures.Resident>(r.creature).m_Citizen;
                bool l = z != Entity.Null && em.HasComponent<TravelPurpose>(z) && em.GetComponentData<TravelPurpose>(z).m_Purpose == Game.Citizens.Purpose.Leisure;
                Entity t = em.HasComponent<Target>(r.creature) ? em.GetComponentData<Target>(r.creature).m_Target : Entity.Null;
                bool ok = t != Entity.Null && em.Exists(t) && (PrefabNameOf(t) ?? "").StartsWith("Ski");
                if (l) leisure++;
                if (ok) target++;
                if ((!l || !ok) && bad.Count < 10)
                    bad.Add($"{EntityId(r.creature)} leisure {l} target {EntityId(t)} {PrefabNameOf(t)}");
            }
            return new JObject { ["riders"] = total, ["leisure"] = leisure, ["lodgeTarget"] = target, ["bad"] = bad };
        }

        private JObject RiderReleaseAll()
        {
            int n = 0;
            foreach (var r in SeatScan(out int _))
                if ((bool)RiderCall("Release", r.creature))
                    n++;
            return new JObject { ["released"] = n };
        }

        // The W14 vanish gate (rider watch / watchread): the seated riders and a control group of ordinary walkers near them, snapshot at
        // one frame with each creature's citizen and Target. watchread sorts each group's creatures that are gone since (not Exists or
        // Deleted): ARRIVED = the citizen is now in the building it was walking to (CurrentBuilding == the watched Target), VANISHED =
        // every other gone creature (a no-path despawn, a stuck loop). Riders still seated are left out. Gate: released vanished share
        // <= control vanished share over the same window. The raw gone shares are reported too.
        private List<(Entity c, Entity z, Entity t)> m_WatchRiders = new List<(Entity, Entity, Entity)>(), m_WatchControl = new List<(Entity, Entity, Entity)>();
        private uint m_WatchFrame;
        private int[] m_WatchDeleted;
        private readonly List<Entity> m_Probe = new List<Entity>();
        private List<(Entity c, Entity z, Entity t)> m_Matched = new List<(Entity, Entity, Entity)>();
        private uint m_MatchedFrame;

        /// <summary>{n}: the matched control. Takes n ordinary walkers (not watched, claimed like the riders: Leisure, the nearest ski lodge)
        /// and places each at the release point of one of the released watched riders (cycled), the way a release does it
        /// (SkiRiderSystem.DevReleaseControl: position, HumanCurrentLane Obsolete, walker reset; traced as control). Call it right after the
        /// release. Default n = the released count, at least 300.</summary>
        private JObject RiderControl(JObject args)
        {
            EntityManager em = EntityManager;
            // The traced release points (deleted riders included, W14 round 3); without the trace, the live released riders' positions.
            var spots = ((List<float3>)RiderCall("DevTraceSpots")).ToList();
            if (spots.Count == 0)
                spots = m_WatchRiders.Where(w => em.Exists(w.c) && !em.HasComponent<Deleted>(w.c) && !em.HasComponent<CurrentVehicle>(w.c))
                    .Select(w => em.GetComponentData<OTransform>(w.c).m_Position).ToList();
            if (spots.Count == 0)
                throw new InvalidOperationException("rider control: no released watched rider to match (call it after the release)");
            int n = (int?)args["n"] ?? Math.Max(300, spots.Count);
            var watched = new HashSet<Entity>(m_WatchRiders.Select(w => w.c));
            float2 town = args["from"] is JArray a ? new float2((float)a[0], (float)a[1]) : float2.zero;
            List<Entity> walkers = SeatPickWalkers(town, n + watched.Count).Where(c => !watched.Contains(c)).Take(n).ToList();
            m_Matched = new List<(Entity, Entity, Entity)>();
            // The riders' own lodge (their watched Target, the most common one), so the control walks to where the riders walk. The
            // nearest lodge sent control walkers released on the mountain top to the summit lodge on the same walk island, while the riders
            // aimed at the base lodge (W14 round 3). The nearest lodge only when no watched rider has a lodge target.
            Entity ridersLodge = m_WatchRiders.Where(w => w.t != Entity.Null && em.Exists(w.t)).GroupBy(w => w.t)
                .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            int placed = 0;
            for (int i = 0; i < walkers.Count; i++)
            {
                float3 at = spots[i % spots.Count];
                Entity lodge = ridersLodge != Entity.Null ? ridersLodge : RiderNearestLodge(at.xz);
                if (lodge != Entity.Null)
                    RiderClaim(walkers[i], lodge);
                if ((bool)RiderCall("DevReleaseControl", walkers[i], at))
                {
                    m_Matched.Add(WatchEntry(walkers[i]));
                    placed++;
                }
            }
            m_MatchedFrame = m_Simulation.frameIndex;
            Mod.Log.Info($"RiderOp control: {placed} matched control walkers placed at {spots.Count} release points at frame {m_MatchedFrame}");
            return new JObject { ["placed"] = placed, ["spots"] = spots.Count, ["frame"] = m_MatchedFrame };
        }

        // ResidentAISystem.DeletedResidentType (decompile 1.7.0f1 ResidentAISystem.cs:467-477), the index of m_DeletedResidents (:4743).
        private static readonly string[] s_DeletedNames =
            { "StuckLoop", "NoPathToHome", "NoPathToHome_AlreadyOutside", "WaitingHome_AlreadyOutside", "NoPath_AlreadyMovingAway", "InvalidVehicleTarget", "Dead" };

        /// <summary>Vanilla's cumulative resident-deletion counters by reason (a [DebugWatchValue] NativeArray, read by reflection after the
        /// tracked jobs complete). Null when the field is missing (another game version).</summary>
        private int[] ResidentDeleted()
        {
            try
            {
                var sys = World.GetExistingSystemManaged<Game.Simulation.ResidentAISystem>();
                FieldInfo f = typeof(Game.Simulation.ResidentAISystem).GetField("m_DeletedResidents", BindingFlags.Instance | BindingFlags.NonPublic);
                if (sys == null || f == null)
                    return null;
                EntityManager.CompleteAllTrackedJobs();
                return ((NativeArray<int>)f.GetValue(sys)).ToArray();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"RiderOp: ResidentAISystem.m_DeletedResidents unreadable: {e.Message}");
                return null;
            }
        }

        private JObject DeletedDelta()
        {
            int[] now = ResidentDeleted();
            var o = new JObject();
            if (now == null || m_WatchDeleted == null)
                return o;
            for (int i = 0; i < now.Length && i < m_WatchDeleted.Length; i++)
                if (now[i] != m_WatchDeleted[i])
                    o[i < s_DeletedNames.Length ? s_DeletedNames[i] : i.ToString()] = now[i] - m_WatchDeleted[i];
            return o;
        }

        /// <summary>{n: 5}: the walker state of n watched riders (picked once per watch, released ones first): PathOwner, path length,
        /// Blocker, Target, Divert, the citizen's TravelPurpose, HumanCurrentLane and Resident flags. A rider still seated shows the state
        /// its seat keeps (the Stuck bit of hypothesis H1 shows up here before the release).</summary>
        private JObject RiderProbe(JObject args)
        {
            EntityManager em = EntityManager;
            int n = (int?)args["n"] ?? 5;
            if (m_Probe.Count == 0)
            {
                IEnumerable<Entity> alive = m_WatchRiders.Select(w => w.c).Where(c => em.Exists(c) && !em.HasComponent<Deleted>(c));
                m_Probe.AddRange(alive.Where(c => !em.HasComponent<CurrentVehicle>(c)).Take(n));
                m_Probe.AddRange(alive.Where(c => em.HasComponent<CurrentVehicle>(c)).Take(n - m_Probe.Count));
            }
            var rows = new JArray();
            int stuckBits = 0, failedBits = 0;
            foreach (Entity c in m_Probe)
            {
                var row = new JObject { ["id"] = EntityId(c) };
                if (!em.Exists(c) || em.HasComponent<Deleted>(c)) { row["gone"] = true; rows.Add(row); continue; }
                row["seated"] = em.HasComponent<CurrentVehicle>(c);
                if (em.HasComponent<PathOwner>(c))
                {
                    PathOwner po = em.GetComponentData<PathOwner>(c);
                    row["path"] = po.m_State.ToString();
                    row["pathIndex"] = po.m_ElementIndex;
                    if ((po.m_State & PathFlags.Stuck) != 0) stuckBits++;
                    if ((po.m_State & PathFlags.Failed) != 0) failedBits++;
                }
                if (em.HasBuffer<PathElement>(c))
                    row["pathLen"] = em.GetBuffer<PathElement>(c, true).Length;
                if (em.HasComponent<Blocker>(c))
                {
                    Blocker b = em.GetComponentData<Blocker>(c);
                    row["blocker"] = $"{EntityId(b.m_Blocker)} {b.m_Type} {b.m_MaxSpeed}";
                }
                Entity t = em.HasComponent<Target>(c) ? em.GetComponentData<Target>(c).m_Target : Entity.Null;
                row["target"] = $"{EntityId(t)} {PrefabNameOf(t)}";
                if (em.HasComponent<Divert>(c))
                {
                    Divert d = em.GetComponentData<Divert>(c);
                    row["divert"] = $"{d.m_Purpose} {EntityId(d.m_Target)} {d.m_Data}";
                }
                if (em.HasComponent<HumanCurrentLane>(c))
                {
                    HumanCurrentLane l = em.GetComponentData<HumanCurrentLane>(c);
                    row["lane"] = $"{EntityId(l.m_Lane)} {l.m_Flags}";
                }
                Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
                row["resident"] = $"{res.m_Flags} timer {res.m_Timer}";
                Entity z = res.m_Citizen;
                if (z != Entity.Null && em.Exists(z))
                {
                    row["purpose"] = em.HasComponent<TravelPurpose>(z) ? em.GetComponentData<TravelPurpose>(z).m_Purpose.ToString() : "none";
                    row["citizenIn"] = em.HasComponent<CurrentBuilding>(z) ? EntityId(em.GetComponentData<CurrentBuilding>(z).m_CurrentBuilding) : "-";
                }
                rows.Add(row);
            }
            return new JObject { ["rows"] = rows, ["stuck"] = stuckBits, ["failed"] = failedBits, ["deletedSinceWatch"] = DeletedDelta(),
                ["frame"] = m_Simulation.frameIndex };
        }

        private (Entity c, Entity z, Entity t) WatchEntry(Entity c)
        {
            EntityManager em = EntityManager;
            Entity z = em.HasComponent<Game.Creatures.Resident>(c) ? em.GetComponentData<Game.Creatures.Resident>(c).m_Citizen : Entity.Null;
            Entity t = em.HasComponent<Target>(c) ? em.GetComponentData<Target>(c).m_Target : Entity.Null;
            return (c, z, t);
        }

        private JObject RiderWatch(JObject args)
        {
            EntityManager em = EntityManager;
            m_WatchRiders = SeatScan(out int _).Select(r => WatchEntry(r.creature)).ToList();
            float2 near = float2.zero;
            if (args["at"] is JArray a)
                near = new float2((float)a[0], (float)a[1]);
            else if (m_WatchRiders.Count > 0)
                near = m_WatchRiders.Aggregate(float2.zero, (s, w) => s + em.GetComponentData<InterpolatedTransform>(w.c).m_Position.xz) / m_WatchRiders.Count;
            m_WatchControl = SeatPickWalkers(near, (int?)args["n"] ?? 300).Select(WatchEntry).ToList();
            m_WatchFrame = m_Simulation.frameIndex;
            m_WatchDeleted = ResidentDeleted();
            m_Probe.Clear();
            m_Matched.Clear();
            Mod.Log.Info($"RiderOp watch: {m_WatchRiders.Count} riders, {m_WatchControl.Count} control walkers near ({near.x:F0}, {near.y:F0}) at frame {m_WatchFrame}");
            return new JObject { ["riders"] = m_WatchRiders.Count, ["control"] = m_WatchControl.Count, ["at"] = new JArray(near.x, near.y), ["frame"] = m_WatchFrame };
        }

        /// <summary>rider traceread: the trace, plus the window-matched gate (W14 round 4). Both groups over the same age since release
        /// (SkiRiderSystem.EarlyWindowFrames): vanished = deleted within it and not arrived, out of the exposed (alive at its end or deleted
        /// before). PASS = VanishGate on riders vs control (one-sided 95 % bound of the share difference <= 5 points). Read it once every
        /// traced creature is at least the window old (the slot waits that long after the control placement).</summary>
        private JObject RiderTraceRead()
        {
            JObject t = JObject.Parse((string)RiderCall("DevTraceRead"));
            int rk = (int)t["riders"]["early"]["vanished"], rn = (int)t["riders"]["early"]["exposed"];
            int ck = (int)t["control"]["early"]["vanished"], cn = (int)t["control"]["early"]["exposed"];
            bool pass = VanishGate.Pass(rk, rn, ck, cn, out double upper);
            VanishGate.Wilson(rk, rn, out double rLo, out double rHi);
            VanishGate.Wilson(ck, cn, out double cLo, out double cHi);
            t["earlyGate"] = new JObject
            {
                ["pass"] = pass, ["upper95"] = double.IsInfinity(upper) ? -1 : Math.Round(upper, 4),
                ["riders"] = $"{rk} / {rn}", ["riderShare"] = rn > 0 ? Math.Round(rk / (double)rn, 4) : 0,
                ["control"] = $"{ck} / {cn}", ["controlShare"] = cn > 0 ? Math.Round(ck / (double)cn, 4) : 0,
                ["riderCI"] = new JArray(Math.Round(rLo, 4), Math.Round(rHi, 4)), ["controlCI"] = new JArray(Math.Round(cLo, 4), Math.Round(cHi, 4)),
            };
            Mod.Log.Info($"RiderOp traceread: early window riders {rk}/{rn}, control {ck}/{cn}, upper95 {upper:F4}: {(pass ? "PASS" : "FAIL")}");
            return t;
        }

        private JObject RiderWatchRead()
        {
            EntityManager em = EntityManager;
            bool Gone(Entity c) => !em.Exists(c) || em.HasComponent<Deleted>(c);
            bool Arrived((Entity c, Entity z, Entity t) w) => w.t != Entity.Null && w.z != Entity.Null && em.Exists(w.z) && !em.HasComponent<Deleted>(w.z) &&
                em.HasComponent<CurrentBuilding>(w.z) && em.GetComponentData<CurrentBuilding>(w.z).m_CurrentBuilding == w.t;
            int seated = 0, released = 0, rGone = 0, rArrived = 0, walking = 0, cGone = 0, cArrived = 0;
            foreach (var w in m_WatchRiders)
            {
                if (Gone(w.c)) { released++; rGone++; if (Arrived(w)) rArrived++; continue; }
                if (em.HasComponent<CurrentVehicle>(w.c)) { seated++; continue; }
                released++;
                if (em.HasComponent<HumanCurrentLane>(w.c) && em.GetComponentData<HumanCurrentLane>(w.c).m_Lane != Entity.Null)
                    walking++;
            }
            foreach (var w in m_WatchControl)
                if (Gone(w.c)) { cGone++; if (Arrived(w)) cArrived++; }
            int mGone = 0, mArrived = 0;
            foreach (var w in m_Matched)
                if (Gone(w.c)) { mGone++; if (Arrived(w)) mArrived++; }
            int rVan = rGone - rArrived, mVan = mGone - mArrived, mN = m_Matched.Count;
            bool gate = VanishGate.Pass(rVan, released, mVan, mN, out double upper);
            VanishGate.Wilson(rVan, released, out double rLo, out double rHi);
            VanishGate.Wilson(mVan, mN, out double mLo, out double mHi);
            int n = m_WatchControl.Count;
            float rs = released > 0 ? (rGone - rArrived) / (float)released : 0f, cs = n > 0 ? (cGone - cArrived) / (float)n : 0f;
            bool pass = mN > 0 ? gate : released > 0 && rs <= cs;   // the matched control when placed, else the city sample
            Mod.Log.Info($"RiderOp watchread: released {released}: gone {rGone} (arrived {rArrived}, vanished {rGone - rArrived} = {rs:P1}), on a lane {walking}; " +
                         $"control {n}: gone {cGone} (arrived {cArrived}, vanished {cGone - cArrived} = {cs:P1}); {seated} still seated; over " +
                         $"{m_Simulation.frameIndex - m_WatchFrame} frames: {(pass ? "PASS" : "FAIL")}");
            return new JObject
            {
                ["seated"] = seated, ["released"] = released, ["releasedGone"] = rGone, ["releasedArrived"] = rArrived, ["releasedOnLane"] = walking,
                ["releasedShare"] = rs, ["control"] = n, ["controlGone"] = cGone, ["controlArrived"] = cArrived, ["controlShare"] = cs,
                ["frames"] = m_Simulation.frameIndex - m_WatchFrame, ["pass"] = pass, ["deletedSinceWatch"] = DeletedDelta(),
                ["matched"] = mN, ["matchedGone"] = mGone, ["matchedArrived"] = mArrived, ["matchedShare"] = mN > 0 ? mVan / (float)mN : 0f,
                ["matchedFrames"] = mN > 0 ? m_Simulation.frameIndex - m_MatchedFrame : 0,
                ["ratio"] = mVan > 0 && mN > 0 && released > 0 ? (rVan / (float)released) / (mVan / (float)mN) : 0f,
                ["upper95"] = double.IsInfinity(upper) ? -1 : Math.Round(upper, 4),
                ["releasedCI"] = new JArray(Math.Round(rLo, 4), Math.Round(rHi, 4)), ["matchedCI"] = new JArray(Math.Round(mLo, 4), Math.Round(mHi, 4)),
            };
        }
    }
}
