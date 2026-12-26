// One lift in one act. An open end of a line takes its station by itself: OpenLine poses it (LiftActRules.PoseFromTips) and stands it where
// the station placer will (StationAlign.PlaceStation), so the plan under the cursor is the plan that is built.
// Ghost: the coming stations and the line without the span beside each of them. The game does not join a line to a station that is not
// built, and a free line end puts a tower into the station's lot. The overlay draws those spans.
// Build: the game judges the ghost first (Checking). Sound: the lift build queue places base, top and line (ResortLiftBuildSystem.BuildAct).
// A refusal there takes the act's stations back and opens the same plan again with the reason (ActFailed).
// Engine notes: EngineNotes/LiftLineToolSystem.md (One act)

using Colossal.Entities;
using Game.City;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Game.UI.Localization;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineToolSystem
    {
        /// <summary>A lift to build in one act, as the ends were picked. First / second are the click order.</summary>
        internal sealed class LiftAct
        {
            internal struct End
            {
                /// <summary>A station that stands, or the node of a loose line end. Both Null = open ground at Point.</summary>
                public Entity Station, Loose;
                public float3 Point;
                public bool Open => Station == Entity.Null && Loose == Entity.Null;
            }

            public LiftOrder Order;
            public End First, Second;
            public bool FirstIsBase;
            /// <summary>The player's towers (LiftLineEdit.TakeEdits).</summary>
            public float[][] Edits;
            public End Base => FirstIsBase ? First : Second;
            public End Top => FirstIsBase ? Second : First;
        }

        /// <summary>The station an open end takes.</summary>
        private struct ComingStation
        {
            public StationDef Def;
            public Entity Prefab;
            public float3 Position, Tip;
            public quaternion Rotation;
            public float RopeY;
            public bool On => Def != null;
        }

        private const int CheckSettleFrames = 2;   // from the first sight of the ghost stations to the verdict: the validation has run
        private ComingStation m_ComingA, m_ComingB;
        private CityConfigurationSystem m_CityConfig;
        private CitySystem m_City;
        private EntityQuery m_TempStationQuery;
        private NativeList<ControlPoint> m_ComingPointA, m_ComingPointB;
        private JobHandle m_ComingJob;
        private RandomSeed m_ComingLook;
        private int m_CheckFrame, m_CheckSeen;
        private bool m_Handed;         // the build queue has the act: this tool waits for the station placer to take over
        private Entity m_PricedStation;   // the ghost station whose price holds the spans the ghost leaves out (PriceGhost)
        private int m_PricedCost;
        private bool m_LandStanding;   // the end under the cursor, or its station, is outside the city's land

        private bool Coming => m_ComingA.On || m_ComingB.On;

        private void CreateAct()
        {
            m_CityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_TempStationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            m_ComingLook = RandomSeed.Next();
            m_ComingPointA = new NativeList<ControlPoint>(1, Allocator.Persistent);
            m_ComingPointB = new NativeList<ControlPoint>(1, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            m_ComingJob.Complete();
            if (m_ComingPointA.IsCreated)
                m_ComingPointA.Dispose();
            if (m_ComingPointB.IsCreated)
                m_ComingPointB.Dispose();
            base.OnDestroy();
        }

        // ---- The coming stations ----

        /// <summary>Stands a station at each open end of the line from the first end to <paramref name="end"/>. False when an open end cannot
        /// get one (no prefab, or the ends are too close together).</summary>
        private bool PlaceComing(LineEnd end)
        {
            m_ComingA = m_ComingB = default;
            bool openA = m_Base.Kind == LiftLineEndKind.Ground, openB = end.Kind == LiftLineEndKind.Ground;
            if (!openA && !openB)
                return true;
            float3 a = EndPos(m_Base), b = EndPos(end);
            bool baseIsA = openA ? LiftActRules.RoleOfGroundEnd(RoleOf(end), a.y, b.y, true) == StationRole.Base
                                 : LiftActRules.RoleOfGroundEnd(RoleOf(m_Base), b.y, a.y, false) == StationRole.Top;
            StationDef baseDef = SkiCatalog.StationOf(m_Type.Index, StationRole.Base), topDef = SkiCatalog.StationOf(m_Type.Index, StationRole.Top);
            StationAlign.LiftPose pose = LiftActRules.PoseFromTips(baseIsA ? a.xz : b.xz, baseIsA ? b.xz : a.xz, baseDef, topDef);
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!pose.Valid || !hd.isCreated)
                return false;
            ComingStation bottom = Stand(baseDef, pose.BasePosition, pose.BaseRotation, hd), top = Stand(topDef, pose.TopPosition, pose.TopRotation, hd);
            if (openA)
                m_ComingA = baseIsA ? bottom : top;
            if (openB)
                m_ComingB = baseIsA ? top : bottom;
            return (!openA || m_ComingA.Prefab != Entity.Null) && (!openB || m_ComingB.Prefab != Entity.Null);
        }

        private ComingStation Stand(StationDef def, float3 position, quaternion rotation, TerrainHeightData hd)
        {
            StationAlign.QueueStation s = StationAlign.PlaceStation(StationAlign.QueueHeightRule, def, position, rotation, p => TerrainUtils.SampleHeight(ref hd, p));
            position.y = s.StationY;
            float3 tip = StationAlign.StubTip(position, rotation, def.StubTipLocalZ, def.StubTipLocalX);
            tip.y = StationJoinRules.StubY(s.StationY);
            return new ComingStation
            {
                Def = def, Prefab = m_Catalog.EntityOf(def.Prefab), Position = position, Rotation = rotation, Tip = tip,
                RopeY = math.isfinite(s.RopeY) ? s.RopeY : m_C.StationEndRope(def, tip.y),
            };
        }

        /// <summary>The coming station as a line end (EndRope's answers for a station that stands).</summary>
        private static float ComingRope(ComingStation s, out string source, out float anchorRun)
        {
            anchorRun = LiftLineInput.ComingStationAnchorRunM(s.Def);
            source = $"the coming {(s.Def.Role == StationRole.Base ? "base" : "top")} station at y {s.Position.y:F2}, anchored {anchorRun:F1} m past the node";
            return s.RopeY;
        }

        private bool Comes(StationRole role) => (m_ComingA.On && m_ComingA.Def.Role == role) || (m_ComingB.On && m_ComingB.Def.Role == role);

        private StationRole? RoleAt(bool first)
        {
            ComingStation s = first ? m_ComingA : m_ComingB;
            return s.On ? s.Def.Role : RoleOf(first ? m_Base : m_Top);
        }

        // ---- City limits ----

        private bool OutsideCity(float2 p) => World.GetExistingSystemManaged<TrailSystem>()?.Land()?.Outside(p) ?? false;

        /// <summary>A corner of the coming station's lot is outside the city's land.</summary>
        private bool OutsideCity(ComingStation s)
        {
            if (!s.On || !EntityManager.TryGetComponent(s.Prefab, out BuildingData lot))
                return false;
            float2 half = new float2(lot.m_LotSize) * 4f;
            for (int i = 0; i < 4; i++)
                if (OutsideCity(LotCorner(s, half, i).xz))
                    return true;
            return false;
        }

        private static float3 LotCorner(ComingStation s, float2 half, int i) =>
            s.Position + math.mul(s.Rotation, new float3(i == 0 || i == 3 ? -half.x : half.x, 0f, i < 2 ? -half.y : half.y));

        // ---- Ghost ----

        private void EmitStations()
        {
            m_ComingJob.Complete();   // the last jobs read the control points
            JobHandle job = m_Deps;
            if (m_ComingA.On)
                job = EmitStation(m_ComingA, m_ComingPointA, job);
            if (m_ComingB.On)
                job = EmitStation(m_ComingB, m_ComingPointB, job);
            m_ComingJob = m_Deps = job;
            m_PricedStation = Entity.Null;
        }

        /// <summary>A plain new building, with the arguments of the station placer (StationPlaceToolSystem.Emit).</summary>
        private JobHandle EmitStation(ComingStation s, NativeList<ControlPoint> point, JobHandle deps)
        {
            point.Clear();
            point.Add(new ControlPoint { m_Position = s.Position, m_HitPosition = s.Position, m_Rotation = s.Rotation });
            return CreateDefinitions(s.Prefab, Entity.Null, Entity.Null, Entity.Null, Entity.Null, Entity.Null, m_CityConfig.defaultTheme, point,
                default(NativeReference<AttachmentData>), editorMode: false, m_CityConfig.leftHandTraffic, removing: false, stamping: false, brushSize,
                math.radians(brushAngle), brushStrength, distance: 0f, UnityEngine.Time.deltaTime, m_ComingLook, Snap.None, Game.Tools.AgeMask.None,
                randomizeAge: true, age: 0.5f, decorationMode: false, default(PlacementOverrides), deps);
        }

        private bool TryGhostStation(ComingStation s, out Entity temp)
        {
            temp = Entity.Null;
            using (NativeArray<Entity> all = m_TempStationQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in all)
                    if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == s.Prefab && (EntityManager.GetComponentData<Temp>(e).m_Flags & TempFlags.Create) != 0 &&
                        EntityManager.TryGetComponent(e, out Game.Objects.Transform t) && math.distance(t.m_Position.xz, s.Position.xz) < 1f)
                    {
                        temp = e;
                        return true;
                    }
            return false;
        }

        /// <summary>The game sums the price at the cursor from its preview. The spans the ghost leaves out go onto a ghost station, so the
        /// game shows one price for the whole lift. Again when the game priced that station anew.</summary>
        private void PriceGhost()
        {
            if (!m_Ghost || !Coming || m_Edit?.Plan == null || !TryGhostStation(m_ComingA.On ? m_ComingA : m_ComingB, out Entity station))
                return;
            Temp t = EntityManager.GetComponentData<Temp>(station);
            if (station == m_PricedStation && t.m_Cost == m_PricedCost)
                return;
            LiftTowerPlan plan = m_Edit.Plan;
            float left = 0f;
            for (int i = 0; i < plan.Spans.Length; i++)
                if (LiftActRules.GhostLeavesOut(i, plan.Spans.Length, m_ComingA.On, m_ComingB.On))
                    left += plan.Spans[i].LengthM;
            t.m_Cost += (int)math.max(0L, LiftActRules.Cost(m_Type, left, false, false));
            EntityManager.SetComponentData(station, t);
            m_PricedStation = station;
            m_PricedCost = t.m_Cost;
        }

        /// <summary>The lots of the coming stations on the ground, also while the mouse moves and no ghost stands.</summary>
        private void DrawComing(OverlayRenderSystem.Buffer buffer)
        {
            for (int k = 0; k < 2; k++)
            {
                ComingStation s = k == 0 ? m_ComingA : m_ComingB;
                if (!s.On || !EntityManager.TryGetComponent(s.Prefab, out BuildingData lot))
                    continue;
                float2 half = new float2(lot.m_LotSize) * 4f;
                UnityEngine.Color c = m_LandStanding && OutsideCity(s) ? TowerColors[1] : StationColor;
                for (int i = 0; i < 4; i++)
                    buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Colossal.Mathematics.Line3.Segment(LotCorner(s, half, i), LotCorner(s, half, (i + 1) % 4)), 0.8f, new float2(1f, 1f));
            }
        }

        // ---- Check, then hand over ----

        private void BeginCheck()
        {
            TryFacts(out _, out _, out long cost);
            Entity city = m_City.City;
            if (city != Entity.Null && EntityManager.TryGetComponent(city, out PlayerMoney money) && money.money < cost)
            {
                Say($"LiftLine [act]: refused — the lift costs about {cost}, the city has {money.money}", T("REFUSED[NotEnoughMoney]"));
                ScriptWaiting("the city cannot pay");
                return;
            }
            if (!m_Ghost || m_GhostEdit != m_Edit || m_GhostRevision != m_Edit.Revision)
            {
                ClearGhost(null);
                EmitCourses(true);
                if (!m_Ghost)
                    return;   // an end is gone, said there
            }
            m_State = ToolState.Checking;
            m_CheckFrame = m_Frame;
            m_CheckSeen = -1;
            m_Handed = false;
        }

        private void UpdateCheck()
        {
            applyMode = ApplyMode.None;
            if (m_Handed)
            {
                if (m_Frame - m_CheckFrame > TempTimeoutFrames && !World.GetOrCreateSystemManaged<ResortLiftBuildSystem>().QueueBusy)
                {
                    m_Handed = false;
                    m_State = ToolState.Edit;   // the queue dropped it: the plan stays with the player
                }
                return;
            }
            if ((m_ComingA.On && !TryGhostStation(m_ComingA, out _)) || (m_ComingB.On && !TryGhostStation(m_ComingB, out _)))
            {
                m_CheckSeen = -1;
                if (m_Frame - m_CheckFrame > TempTimeoutFrames)
                    CheckRefused($"the game made no preview of the stations in {TempTimeoutFrames} frames", T("REFUSED[Other]"));
                return;
            }
            if (m_CheckSeen < 0)
                m_CheckSeen = m_Frame;
            if (m_Frame - m_CheckSeen < CheckSettleFrames)
                return;
            if (!m_ErrorQuery.IsEmptyIgnoreFilter && GhostError(out string error, out StationRole? role))
            {
                string kinds = DescribeErrors(out string summary, out _);
                CheckRefused(summary + kinds, ActNotice(error, role));
                return;
            }
            LiftAct act = MakeAct();
            if (!World.GetOrCreateSystemManaged<ResortLiftBuildSystem>().BuildAct(act))
            {
                CheckRefused("the lift build queue is busy", T("QUEUE_BUSY"));
                return;
            }
            m_Handed = true;
            m_CheckFrame = m_Frame;
            Mod.Log.Info($"LiftLine [act]: the game takes both stations and the line — {Describe(m_Base)} -> {Describe(m_Top)} goes to the lift build queue, " +
                         $"about {act.Order.Cost} with both stations; {m_Edit.Describe()}");
        }

        private void CheckRefused(string why, LocalizedString notice)
        {
            m_State = ToolState.Edit;   // the ghost stays, with the game's icons on it
            Mod.Log.Warn($"LiftLine [act]: NOT BUILT, nothing placed — {why}");
            LastMessage = "Build refused: " + why;
            m_Notice = notice;
            m_NoticeTime = UnityEngine.Time.unscaledTime;
            ScriptWaiting(why);
        }

        /// <summary>What the game holds against the ghost: the error type and the station it lies on (null = the line). An overlap between two
        /// new parts of the ghost does not count: the queue builds them one after the other, and the game judges each against what stands.</summary>
        private bool GhostError(out string error, out StationRole? role)
        {
            error = null;
            role = null;
            bool own = false;
            using (NativeArray<Entity> flagged = m_ErrorQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in flagged)
                {
                    if (!EntityManager.TryGetBuffer(e, true, out DynamicBuffer<IconElement> icons))
                        continue;
                    for (int k = 0; k < icons.Length; k++)
                    {
                        Entity icon = icons[k].m_Icon;
                        if (!EntityManager.TryGetComponent(icon, out PrefabRef kind) || !EntityManager.TryGetComponent(kind.m_Prefab, out ToolErrorData data))
                            continue;
                        string type = data.m_Error.ToString();
                        if (type == nameof(ErrorType.OverlapExisting) && EntityManager.TryGetComponent(icon, out Target target) &&
                            EntityManager.TryGetComponent(target.m_Target, out Temp part) && (part.m_Flags & TempFlags.Create) != 0)
                        {
                            own = true;
                            continue;
                        }
                        StationRole? on = StationOf(e);
                        if (error == null || (role == null && on != null))
                        {
                            error = type;
                            role = on;
                        }
                    }
                }
            if (error == null && !own)
                error = "Other";   // flagged without an icon
            return error != null;
        }

        /// <summary>The coming station a ghost part belongs to (its owners, up to the building).</summary>
        private StationRole? StationOf(Entity e)
        {
            for (int i = 0; i < 8 && e != Entity.Null; i++)
            {
                if (EntityManager.TryGetComponent(e, out PrefabRef prefab))
                {
                    if (m_ComingA.On && prefab.m_Prefab == m_ComingA.Prefab)
                        return m_ComingA.Def.Role;
                    if (m_ComingB.On && prefab.m_Prefab == m_ComingB.Prefab)
                        return m_ComingB.Def.Role;
                }
                e = EntityManager.TryGetComponent(e, out Owner owner) ? owner.m_Owner : Entity.Null;
            }
            return null;
        }

        /// <summary>The player's sentence for a refusal. Land and money are about the whole lift, anything else on a station is about its place.</summary>
        private static LocalizedString ActNotice(string error, StationRole? role)
        {
            if (error == nameof(ErrorType.ExceedsCityLimits) || error == nameof(ErrorType.NotEnoughMoney) || role == null)
                return RefusedBuild(error);
            return role == StationRole.Base ? T("REFUSED_BASE") : T("REFUSED_TOP");
        }

        private LiftAct MakeAct()
        {
            bool firstIsBase = m_ComingA.On ? m_ComingA.Def.Role == StationRole.Base : m_ComingB.Def.Role == StationRole.Top;
            // The ends as clicked, not the stubs: the same numbers give the same poses again (PlaceComing).
            float2 first = EndPos(m_Base).xz, second = EndPos(m_Top).xz;
            return new LiftAct
            {
                Order = LiftOrder.FromTips("hand " + m_Type.Id, m_Type, firstIsBase ? first : second, firstIsBase ? second : first,
                                           LiftActRules.Cost(m_Type, m_Edit.LengthM, true, true)),
                FirstIsBase = firstIsBase, First = ActEnd(m_Base), Second = ActEnd(m_Top), Edits = m_Edit.Edits,
            };
        }

        private static LiftAct.End ActEnd(LineEnd e) => new LiftAct.End
        {
            Station = e.Kind == LiftLineEndKind.Station ? e.Station : Entity.Null, Loose = e.Kind == LiftLineEndKind.LooseEnd ? e.Node : Entity.Null, Point = e.Pos,
        };

        // ---- The queue's calls ----

        /// <summary>The act's line, between the stations that stand now. It keeps the click order, so the player's towers keep their places.</summary>
        internal ScriptTicket TryActivateForAct(LiftAct act, Entity baseStation, Entity topStation)
        {
            var t = new ScriptTicket
            {
                Serial = ++m_ScriptSerial, Why = act.Order.Name, Type = act.Order.Type, AutoBuild = true, Act = act,
                StationA = act.FirstIsBase ? baseStation : topStation, StationB = act.FirstIsBase ? topStation : baseStation,
            };
            return StartScript(t, $"one act, stations {SkiLog.Ent(baseStation)} / {SkiLog.Ent(topStation)}");
        }

        /// <summary>The act ended without a lift and its stations are gone. The same plan opens again, with the reason.</summary>
        internal void ActFailed(LiftAct act, string reasonKey, LocalizedString? notice)
        {
            StartScript(new ScriptTicket
            {
                Serial = ++m_ScriptSerial, Why = act.Order.Name + " again", Type = act.Order.Type, Act = act, Reopens = true, StationA = act.First.Station,
                StationB = act.Second.Station, Notice = notice ?? ReasonNotice(reasonKey),
            }, "the plan of an act that did not build (" + reasonKey + ")");
        }

        /// <summary>The line of a failed act leaves the tool before its stations go.</summary>
        internal void DropAct(ScriptTicket t)
        {
            if (!IsActive || t == null || m_Script != t)
                return;
            m_Script = null;
            ClearGhost("the act takes its stations back");
            Reset("act taken back");
        }

        private static LocalizedString ReasonNotice(string reasonKey)
        {
            switch (LiftActRules.ReasonOf(reasonKey, out string error))
            {
                case ActReason.Money: return T("REFUSED[NotEnoughMoney]");
                case ActReason.Base: return ActNotice(error, StationRole.Base);
                case ActReason.Top: return ActNotice(error, StationRole.Top);
                default: return T("ACT_BACK");
            }
        }

        /// <summary>One end of a scripted act: the station there now, the loose end, or open ground.</summary>
        private bool TryActEnd(LiftAct.End e, Entity station, out LineEnd end, ref LiftTypeDef type)
        {
            if (station != Entity.Null)
                return ScriptStationEnd(station, out end, out type);
            if (e.Loose != Entity.Null)
            {
                end = new LineEnd { Kind = LiftLineEndKind.LooseEnd, Node = e.Loose, Pos = e.Point };
                if (EntityManager.HasComponent<Game.Net.Node>(e.Loose) && !EntityManager.HasComponent<Deleted>(e.Loose))
                    return true;
                Say("LiftLine [act]: the loose end is gone", T("END_GONE"));
                return false;
            }
            float3 p = GroundPoint(new float3(e.Point.x, float.NaN, e.Point.z));
            end = new LineEnd { Kind = LiftLineEndKind.Ground, Pos = p };
            return math.all(math.isfinite(p));
        }
    }
}
