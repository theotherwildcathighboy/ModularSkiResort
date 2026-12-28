// SkiResortHubUISystem.DrawRun.cs - the Trail tile and its option row in the hub's build dock.
// The strip's run tile (id runGroomed, kept for gate R16 and the saved tile order) opens THE trail tool (TrailStrokeToolSystem). No hub
// path opens the vanilla area tool with a run prefab, so none paints a 1.0-style run area. Retired tiles stay in the catalog, not sent.
// The option row (binding `drawRun`, bindings.ts DrawRun) sets the kind and flags the tool builds with (TrailStrokeToolSystem.Kind / Flags).
// setDrawRun "ground" and "bowl" are the Shape row (a trail, a graded road = the tool's Cat track mode, dig only, a bowl), "evenSlope" and
// "trackGuns" options of a graded road, "target" the Keep to row, "direct" build on release; "create" / "cancel" the dock's cells, "op", "park", "deletePicked", "regrade" the picked trail's bar.
// Engine notes: EngineNotes/SkiResortHubUISystem.DrawRun.md
using System;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public partial class SkiResortHubUISystem
    {
        /// <summary>`drawRun` (bindings.ts DrawRun): the option row's state. Active while the trail tool is open.</summary>
        public struct HubDrawRun : IJsonWritable, IEquatable<HubDrawRun>
        {
            public bool Active, Bowl, Groomed, Guns, Lights;
            public bool Park;      // the tool is in park mode (Edit features); ParkPick = the palette index
            public int ParkPick;
            public bool Signs;           // a new trail gets its signs (FlagSignsOff clear)
            public Entity ParkTrail;     // the park mode's trail (Entity.Null: off)
            public string ParkTrailName;
            public bool Pending;          // a drawn trail waits for Create
            public string PendingBlock;   // why Create is off ("" = it may go)
            public bool CatTrack;         // the tool is in Cat track mode
            public bool SkiWay;           // Cat track mode's Dig only check (off at each load)
            public bool EvenSlope;        // Cat track mode: one straight ramp (the option CatTrackGradeConstant, saved)
            public bool SmoothRolls;      // Cat track mode: never uphill (the option CatTrackSmoothRolls, saved); never on with EvenSlope
            public bool TrackGuns;        // a new cat track gets snowmaking (on at each load)
            public bool Snap;             // the tool snaps to lift stations and built trails (on at start)
            public int GunTrails, Drawn;  // the pending trails that get snow guns, of how many
            public float GunsHa;          // with a pump house: the ski area's snow guns with the drawn trails, ha; else -1
            public float FeedHa, FeedC;   // what its pumps feed at that air
            public bool FeedOff;          // every pump house there is off
            public bool Direct;           // a stroke is built when the button comes up (on at start)
            public Entity Picked;         // the picked trail: it shows its handles (Entity.Null: none)
            public string PickedName;
            public int PickedKind;        // its TrailRules kind (0: none is picked)
            public int PickedRefund;      // what its delete gives back
            public int Op;                // TrailOp: the bar's act that waits for a press on it
            public int Target;            // Keep to: the hardest band a new trail may get (a SlopeBand 1..3), 0 any
            public int RegradeTo;         // the band the picked trail can be regraded to (a SlopeBand 1..3), 0 no offer
            public int Regrade;           // RegradeStage
            public float RegradeEarth, RegradeDepth;   // Open: the earth it moves, m3, and its deepest cut or fill, m. Refused: the depth it would need
            public int RegradeCost;       // Open: its price
            public string RegradeWhy;     // Refused: the reason (hubText.ts REGRADE_WHY). Open: "MONEY" when the city cannot pay

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.DrawRun");
                writer.PropertyName("active");
                writer.Write(Active);
                writer.PropertyName("bowl");
                writer.Write(Bowl);
                writer.PropertyName("groomed");
                writer.Write(Groomed);
                writer.PropertyName("guns");
                writer.Write(Guns);
                writer.PropertyName("lights");
                writer.Write(Lights);
                writer.PropertyName("park");
                writer.Write(Park);
                writer.PropertyName("parkPick");
                writer.Write(ParkPick);
                writer.PropertyName("signs");
                writer.Write(Signs);
                writer.PropertyName("parkTrail");
                UnityWriters.Write(writer, ParkTrail);
                writer.PropertyName("parkTrailName");
                writer.Write(ParkTrailName ?? "");
                writer.PropertyName("pending");
                writer.Write(Pending);
                writer.PropertyName("pendingBlock");
                writer.Write(PendingBlock ?? "");
                writer.PropertyName("catTrack");
                writer.Write(CatTrack);
                writer.PropertyName("skiWay");
                writer.Write(SkiWay);
                writer.PropertyName("evenSlope");
                writer.Write(EvenSlope);
                writer.PropertyName("smoothRolls");
                writer.Write(SmoothRolls);
                writer.PropertyName("trackGuns");
                writer.Write(TrackGuns);
                writer.PropertyName("snap");
                writer.Write(Snap);
                writer.PropertyName("gunTrails");
                writer.Write(GunTrails);
                writer.PropertyName("drawn");
                writer.Write(Drawn);
                writer.PropertyName("gunsHa");
                writer.Write(GunsHa);
                writer.PropertyName("feedHa");
                writer.Write(FeedHa);
                writer.PropertyName("feedC");
                writer.Write(FeedC);
                writer.PropertyName("feedOff");
                writer.Write(FeedOff);
                writer.PropertyName("direct");
                writer.Write(Direct);
                writer.PropertyName("picked");
                UnityWriters.Write(writer, Picked);
                writer.PropertyName("pickedName");
                writer.Write(PickedName ?? "");
                writer.PropertyName("pickedKind");
                writer.Write(PickedKind);
                writer.PropertyName("pickedRefund");
                writer.Write(PickedRefund);
                writer.PropertyName("op");
                writer.Write(Op);
                writer.PropertyName("target");
                writer.Write(Target);
                writer.PropertyName("regradeTo");
                writer.Write(RegradeTo);
                writer.PropertyName("regrade");
                writer.Write(Regrade);
                writer.PropertyName("regradeEarth");
                writer.Write(RegradeEarth);
                writer.PropertyName("regradeDepth");
                writer.Write(RegradeDepth);
                writer.PropertyName("regradeCost");
                writer.Write(RegradeCost);
                writer.PropertyName("regradeWhy");
                writer.Write(RegradeWhy ?? "");
                writer.TypeEnd();
            }

            public bool Equals(HubDrawRun o) =>
                Active == o.Active && Bowl == o.Bowl && Groomed == o.Groomed && Guns == o.Guns && Lights == o.Lights && Park == o.Park &&
                ParkPick == o.ParkPick && Signs == o.Signs && ParkTrail == o.ParkTrail &&
                ParkTrailName == o.ParkTrailName && Pending == o.Pending && PendingBlock == o.PendingBlock && CatTrack == o.CatTrack &&
                SkiWay == o.SkiWay && EvenSlope == o.EvenSlope && SmoothRolls == o.SmoothRolls && TrackGuns == o.TrackGuns && Snap == o.Snap &&
                GunTrails == o.GunTrails && Drawn == o.Drawn && GunsHa == o.GunsHa && FeedHa == o.FeedHa && FeedC == o.FeedC && FeedOff == o.FeedOff &&
                Direct == o.Direct && Picked == o.Picked && PickedName == o.PickedName && PickedKind == o.PickedKind && PickedRefund == o.PickedRefund && Op == o.Op && Target == o.Target &&
                RegradeTo == o.RegradeTo && Regrade == o.Regrade && RegradeEarth == o.RegradeEarth && RegradeDepth == o.RegradeDepth && RegradeCost == o.RegradeCost &&
                RegradeWhy == o.RegradeWhy;
            public override bool Equals(object obj) => obj is HubDrawRun o && Equals(o);
            public override int GetHashCode() => (Active ? 1 : 0) | (Bowl ? 2 : 0) | (Groomed ? 4 : 0) | (Guns ? 8 : 0) | (Lights ? 16 : 0);
        }

        private const string RunItemId = "runGroomed", NaturalItemId = "runNatural";

        private ValueBinding<HubDrawRun> m_DrawRunBinding;
        private bool m_DrawGroomed = true, m_DrawLights, m_DrawBowl, m_DrawSigns = true, m_DrawCatTrack, m_DrawSnap = true;
        private Entity m_ParkNameOf = Entity.Null;   // the trail m_ParkName belongs to (RunName walks the run list: once per trail)
        private string m_ParkName = "";
        private Entity m_PickedNameOf = Entity.Null;   // the same for the picked trail
        private string m_PickedName = "";
        private int m_PickedNameVersion = -1, m_PickedKind, m_PickedRefund;
        private TrailStrokeToolSystem m_TrailTool;
        private TrailSystem m_TrailSystem;

        /// <summary>The trail tool and the trail system (Mod.cs registers both; null-safe when either is missing).</summary>
        private TrailStrokeToolSystem TrailTool => m_TrailTool ?? (m_TrailTool = World.GetExistingSystemManaged<TrailStrokeToolSystem>());
        private TrailSystem Trails => m_TrailSystem ?? (m_TrailSystem = World.GetExistingSystemManaged<TrailSystem>());

        /// <summary>A retired tile id the strip does not show: the Trail tile draws both looks, snowmaking or lights are its options, and cat
        /// tracks are its Cat track mode (the prefab and catalog row stay: old area tracks load, bind and bill).</summary>
        private static bool IsRetiredRunItem(string id) => id == NaturalItemId || id == "runSnowmaking" || id == "runNight" || id == "runCatTrack";

        private static bool IsTrailItem(int item) => item >= 0 && Items[item].Id == RunItemId;

        /// <summary>ActiveItemIndex for the strip: the natural look lights the Trail tile (an old save's area tool, if any).</summary>
        private static int StripItem(int item)
        {
            return item >= 0 && Items[item].Id == NaturalItemId ? IndexOfItem(RunItemId) : item;
        }

        private bool TrailToolActive => TrailTool != null && m_TrailTool.Active;

        private bool DrawRowActive => TrailToolActive;

        /// <summary>The kind and flags the trail tool builds with, from the row (features only on a groomed trail).</summary>
        private void ApplyDrawToTool()
        {
            TrailStrokeToolSystem tool = TrailTool;
            if (tool == null)
                return;
            tool.Kind = m_DrawGroomed ? TrailRules.TrailGroomed : TrailRules.TrailNatural;
            int flags = tool.Flags & ~TrailRules.FeatureMask;
            if (m_DrawLights)
                flags |= TrailRules.FlagLights;   // a natural trail drops it (TrailRules.NewFlags)
            flags &= ~TrailRules.FlagSignsOff;
            if (!m_DrawSigns)
                flags |= TrailRules.FlagSignsOff;
            tool.Flags = flags;
            if (!TrailToolActive)
                tool.GunsArea = m_SelectedResort;   // until the cursor is on the ground (TrailStrokeToolSystem.Guns.cs)
            tool.SetSnapping(m_DrawSnap, "hub row");
        }

        /// <summary>The Trail tile: opens the trail tool in the row's mode (Trail or Bowl). The caller handled "already active = stop" and the
        /// progression lock.</summary>
        private void LaunchTrailTool(string id, string source)
        {
            TrailStrokeToolSystem tool = TrailTool;
            if (tool == null)
            {
                Mod.Log.Warn($"Hub [launch] {id} refused — the trail tool is not registered ({source})");
                LastTriggerText = $"launch {id}: no trail tool";
                return;
            }
            ApplyDrawToTool();
            string why = "hub tile " + id + SourceSuffix(source);
            string r = m_DrawBowl ? tool.ActivateArea(0f, why) : m_DrawCatTrack ? tool.ActivateCatTrack(why) : tool.ActivateStroke(why);
            Mod.Log.Info($"Hub [launch] {id} -> {r} (kind {tool.Kind}, flags 0x{tool.Flags:X}) ({source})");
            LastTriggerText = $"launch {id}: {r}";
            PushDrawRun();
        }

        private void PushDrawRun()
        {
            bool active = DrawRowActive;
            if (active)
            {
                m_DrawBowl = m_TrailTool.AreaMode;   // the toggle key cycles the mode too (TrailHotkeySystem): the row follows the tool
                m_DrawCatTrack = m_TrailTool.CatTrackMode;
            }
            Entity parkTrail = active ? m_TrailTool.ParkTarget : Entity.Null;
            if (parkTrail != m_ParkNameOf)
            {
                m_ParkNameOf = parkTrail;
                m_ParkName = parkTrail == Entity.Null ? "" : RunName(parkTrail);
            }
            Entity picked = active ? m_TrailTool.Picked : Entity.Null;
            if (picked != m_PickedNameOf || (picked != Entity.Null && Trails != null && m_TrailSystem.Version != m_PickedNameVersion))
            {
                m_PickedNameOf = picked;
                m_PickedNameVersion = Trails != null ? m_TrailSystem.Version : -1;
                m_PickedName = picked == Entity.Null ? "" : RunName(picked);
                SkiTrail trail = picked != Entity.Null && Trails != null && m_TrailSystem.IsLiveTrail(picked) ? EntityManager.GetComponentData<SkiTrail>(picked) : default;
                m_PickedKind = trail.m_Kind;
                m_PickedRefund = TrailRules.Refund(trail.m_Paid);
            }
            RegradeStage regrade = picked != Entity.Null ? m_TrailTool.Regrading : RegradeStage.None;
            bool regraded = regrade == RegradeStage.Open;
            bool feeds = active && m_TrailTool.GunsFeedKnown;
            SkiOperationsSystem.PumpFeed feed = feeds ? m_TrailTool.GunsFeed : default;
            m_DrawRunBinding?.Update(new HubDrawRun
            {
                Active = active,
                Bowl = m_DrawBowl,
                Groomed = m_DrawGroomed,
                Guns = active && m_TrailTool.GunsOn,
                Lights = m_DrawLights,
                Park = active && m_TrailTool.ParkMode,
                ParkPick = TrailTool?.ParkPick ?? 0,
                Signs = m_DrawSigns,
                ParkTrail = parkTrail,
                ParkTrailName = m_ParkName,
                Pending = active && m_TrailTool.HasPending,
                PendingBlock = active && m_TrailTool.HasPending ? m_TrailTool.PendingBlock ?? "" : "",
                CatTrack = m_DrawCatTrack,
                SkiWay = TrailTool?.SkiWay ?? false,
                EvenSlope = Mod.Settings?.CatTrackGradeConstant ?? false,
                SmoothRolls = (Mod.Settings?.CatTrackSmoothRolls ?? false) && !Mod.Settings.CatTrackGradeConstant,
                TrackGuns = TrailTool?.CatGuns ?? true,
                Snap = m_DrawSnap,
                GunTrails = active ? m_TrailTool.GunsPieces : 0,
                Drawn = active && m_TrailTool.HasPending ? m_TrailTool.Pending.Count : 0,
                GunsHa = feeds ? OperationsRowRules.Tenth(feed.GunsHa) : -1f,
                FeedHa = OperationsRowRules.Tenth(feed.CanHa),
                FeedC = OperationsRowRules.Tenth(feed.AirC),
                FeedOff = feed.Off,
                Direct = TrailTool?.BuildOnRelease ?? true,
                Picked = picked,
                PickedName = m_PickedName,
                PickedKind = m_PickedKind,
                PickedRefund = m_PickedRefund,
                Op = active ? (int)m_TrailTool.Op : 0,
                Target = (int)(TrailTool?.TargetBand ?? SlopeBand.Flat),
                RegradeTo = picked != Entity.Null ? (int)m_TrailTool.RegradeTo : 0,
                Regrade = (int)regrade,
                RegradeEarth = regraded ? Unity.Mathematics.math.round(m_TrailTool.Regrade.EarthM3) : 0f,
                RegradeDepth = (regraded || regrade == RegradeStage.Refused) && m_TrailTool.Regrade != null ? (regraded ? OperationsRowRules.Tenth(m_TrailTool.Regrade.DepthM) : Unity.Mathematics.math.ceil(m_TrailTool.Regrade.DepthM)) : 0f,
                RegradeCost = regraded ? m_TrailTool.RegradeCost : 0,
                RegradeWhy = regraded && Trails != null && !TrailRules.CanPay(m_TrailSystem.CityMoney, m_TrailTool.RegradeCost) ? "MONEY"
                    : regrade == RegradeStage.Refused ? m_TrailTool.RegradeWhy : "",
            });
        }

        /// <summary>setDrawRun(key, value), 0 / 1: "groomed", "guns", "lights", "signs" (the tool builds with them from its next stroke), "bowl"
        /// and "ground" (a TrailGround of new trails; both switch the open tool's mode), "evenSlope" and "smoothRolls" (a graded road's checks, saved; one turns the other off), "trackGuns"
        /// (snowmaking on new graded roads), "snap" (the tool's snapping), "park" (1 = the picked trail's park features; 0 = back to it),
        /// "direct" (build on release), "target" (Keep to: 0 any, else a SlopeBand 1..3), "create" / "cancel" (the pending trail; the value is ignored), "op" (a TrailOp on the picked trail,
        /// the same again = off), "deletePicked" and "regrade" (1 = show the plan, 2 = build it, 0 = back).</summary>
        private void ApplyDrawRun(string key, int value, string source)
        {
            bool on = value != 0;
            switch (key)
            {
                case "groomed":
                    m_DrawGroomed = on;
                    break;
                case "guns":
                    if (TrailTool != null)
                        m_TrailTool.GunsChoice = on;
                    break;
                case "lights":
                    m_DrawLights = on;
                    break;
                case "trackGuns":
                    if (TrailTool != null)
                        m_TrailTool.CatGuns = on;
                    break;
                case "snap":
                    m_DrawSnap = on;
                    break;
                case "signs":
                    m_DrawSigns = on;
                    break;
                case "park":
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    string why = "hub dock" + SourceSuffix(source);
                    string r;
                    if (!TrailToolActive)
                        r = "the trail tool is not open";
                    else if (on)
                    {
                        Entity trail = tool.Picked;
                        if (trail == Entity.Null || Trails == null || !m_TrailSystem.IsLiveTrail(trail) ||
                            !TerrainParkRules.ParkKind(EntityManager.GetComponentData<SkiTrail>(trail).m_Kind))
                            r = "no groomed trail is picked";
                        else
                        {
                            r = tool.ActivatePark(trail, why);
                            m_DrawBowl = m_DrawCatTrack = false;
                        }
                    }
                    else if (tool.ParkMode)
                    {
                        Entity trail = tool.ParkTarget;
                        r = tool.ActivateStroke(why);
                        tool.PickTrail(trail, why);
                    }
                    else
                        r = "not in park mode";
                    Mod.Log.Info($"Hub [draw] park = {value} -> {r} ({source})");
                    LastTriggerText = $"setDrawRun {key} {value}: {r}";
                    PushDrawRun();
                    return;
                }
                case "ground":   // the Shape row's Trail, Graded road and Dig only (TrailGround)
                {
                    string why = "hub row" + SourceSuffix(source);
                    m_DrawCatTrack = on;
                    m_DrawBowl = false;
                    if (on)
                        TrailTool?.SetSkiWay(value == (int)TrailGround.DigOnly, why);
                    if (TrailToolActive && (m_TrailTool.CatTrackMode != on || m_TrailTool.AreaMode))
                    {
                        if (on)
                            m_TrailTool.ActivateCatTrack(why);
                        else
                            m_TrailTool.ActivateStroke(why);
                    }
                    break;
                }
                case "evenSlope":   // a graded road's checks: hidden options, so they stay for the next game (UpdateGrade re-solves the pieces)
                case "smoothRolls":
                {
                    var settings = Mod.Settings;
                    if (settings == null)
                        break;
                    bool even = key == "evenSlope" ? on : settings.CatTrackGradeConstant && !on;
                    bool smooth = key == "smoothRolls" ? on : settings.CatTrackSmoothRolls && !on;
                    if (settings.CatTrackGradeConstant != even || settings.CatTrackSmoothRolls != smooth)
                    {
                        settings.CatTrackGradeConstant = even;
                        settings.CatTrackSmoothRolls = smooth;
                        settings.ApplyAndSave();
                    }
                    break;
                }
                case "bowl":
                    m_DrawBowl = on;
                    if (on)
                        m_DrawCatTrack = false;
                    if (TrailToolActive && m_TrailTool.AreaMode != on)
                    {
                        string why = "hub row" + SourceSuffix(source);
                        if (on)
                            m_TrailTool.ActivateArea(0f, why);
                        else
                            m_TrailTool.ActivateStroke(why);
                    }
                    break;
                case "direct":
                    TrailTool?.SetBuildOnRelease(on, "hub row" + SourceSuffix(source));
                    LastTriggerText = $"setDrawRun {key} {value}";
                    PushDrawRun();
                    return;
                case "target":   // the Keep to row
                    TrailTool?.SetTarget(value, "hub row" + SourceSuffix(source));
                    LastTriggerText = $"setDrawRun {key} {value}";
                    PushDrawRun();
                    return;
                case "regrade":   // the tool takes it in its own update (this phase is before it)
                    if (TrailToolActive)
                        m_TrailTool.ClickRegrade(value);
                    LastTriggerText = $"setDrawRun {key} {value}";
                    return;
                case "op":
                case "deletePicked":
                {
                    string r = !TrailToolActive || m_TrailTool.Picked == Entity.Null ? "no trail is picked"
                        : key == "op" ? m_TrailTool.SetOp(value >= 0 && value <= (int)TrailOp.Point ? (TrailOp)value : TrailOp.None, "hub dock" + SourceSuffix(source))
                        : "delete queued";
                    if (r == "delete queued")
                        Trails?.RequestDelete(m_TrailTool.Picked, "hub dock" + SourceSuffix(source));
                    Mod.Log.Info($"Hub [draw] {key} {value} -> {r} ({source})");
                    LastTriggerText = $"setDrawRun {key} {value}: {r}";
                    PushDrawRun();
                    return;
                }
                case "create":   // the dock's Create cell (the Build key creates through TrailHotkeySystem)
                case "cancel":   // the dock's Cancel cell
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    string why = "hub dock" + SourceSuffix(source);
                    string r = tool == null ? "no trail tool" : key == "create" ? tool.CreatePending(why) : tool.CancelPending(why);
                    Mod.Log.Info($"Hub [draw] {key} -> {r} ({source})");
                    LastTriggerText = $"setDrawRun {key}: {r}";
                    PushDrawRun();
                    return;
                }
                case "parkPick":   // the palette pick of the park mode
                    TrailTool?.SetParkPick(value, "hub row" + SourceSuffix(source));
                    LastTriggerText = $"setDrawRun {key} {value}";
                    PushDrawRun();
                    return;
                default:
                    LastTriggerText = $"setDrawRun {key}: unknown key";
                    return;
            }
            ApplyDrawToTool();
            Mod.Log.Info($"Hub [draw] {key} = {value}: groomed {m_DrawGroomed}, guns {TrailTool?.GunsOn}, lights {m_DrawLights}, signs {m_DrawSigns}, bowl {m_DrawBowl}, " +
                         $"cat track {m_DrawCatTrack}, dig only {TrailTool?.SkiWay ?? false}, even slope {Mod.Settings?.CatTrackGradeConstant ?? false}, smooth rolls {Mod.Settings?.CatTrackSmoothRolls ?? false}, track guns {TrailTool?.CatGuns}, snapping {m_DrawSnap} ({source})");
            LastTriggerText = $"setDrawRun {key} {value}";
            PushDrawRun();
        }
    }
}
