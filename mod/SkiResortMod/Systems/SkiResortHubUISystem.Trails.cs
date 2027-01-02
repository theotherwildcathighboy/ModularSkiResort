// SkiResortHubUISystem.Trails.cs - the Runs view's trail rows. A picked trail's context area: Edit (opens the trail
// tool in the trail's mode and flies to it; the tool's handles do the editing), the trash (TrailSystem.RequestDelete: refunded, undoable)
// and Snow guns / Lights as on / off (TrailSystem.RequestFeatures with KeepKind: the one-time step is billed there, the props follow).
// Groomed stays setRunGroomed (SkiRunReemitSystem already routes a trail to TrailSystem.RequestGroomed). A cat track keeps deleteCatTrack
// (SkiCatTrackDeleteSystem routes a trail cat track to TrailSystem itself).
// Signs on / off sets the trail's FlagSignsOff through the same RequestFeatures (free, undoable, any corridor kind;
// TrailSignSystem re-plans from the flag). The Ground option and the row's Undo: TrailSystem.Ground.cs.
// Every request is queued: TrailSystem applies it at its PostTool update, so no Deleted tag is added from UIUpdate (gate UIPHASEDEL).
// Closed sets or clears the trail's FlagClosed (TrailSystem.RequestClosed: the features edit
// with the mask FlagClosed alone, free, undoable, any trail kind). The readers were there before the writer: HazardRules.TakesSkiers (the
// routing, through TrailRunSource's Open), TrailSignRules.ShowsClosed (the ropes), SkiResortDaySystem.WatchTrails (no event), the stats'
// runsClosed. And the lift row's Edit (editLift): THE lift tool's own entry, the one the lift-line tile uses (TryActivate with the row's
// lift type: its first step is the section redo, LiftLineToolSystem.Sections.cs), then the focusLift camera path (the gap while a section
// is missing, else the whole lift). No second edit path. Closing it again is the UI's liftLineToggle.

using System;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private void OnSetTrailGuns(Entity trail, bool on) =>
            Trigger("setTrailGuns", new Request { Kind = RequestKind.SetTrailFeature, Entity = trail, Bool = on, Int = TrailRules.FlagSnowmaking });

        private void OnSetTrailLights(Entity trail, bool on) =>
            Trigger("setTrailLights", new Request { Kind = RequestKind.SetTrailFeature, Entity = trail, Bool = on, Int = TrailRules.FlagLights });

        private void OnSetTrailSigns(Entity trail, bool on) =>
            Trigger("setTrailSigns", new Request { Kind = RequestKind.SetTrailSigns, Entity = trail, Bool = on });

        private void OnDeleteTrail(Entity trail) =>
            Trigger("deleteTrail", new Request { Kind = RequestKind.DeleteTrail, Entity = trail });

        private void OnEditTrail(Entity trail) =>
            Trigger("editTrail", new Request { Kind = RequestKind.EditTrail, Entity = trail });

        // The terrain park rows. Park on / off, Auto line and Clear queue TrailSystem's park actions (refunds, one
        // undo step each); Edit features opens the trail tool's park mode on the trail and flies to it.
        private void OnSetTrailPark(Entity trail, bool on) =>
            Trigger("setTrailPark", new Request { Kind = RequestKind.SetTrailPark, Entity = trail, Bool = on });

        private void OnEditParkFeatures(Entity trail) =>
            Trigger("editParkFeatures", new Request { Kind = RequestKind.EditParkFeatures, Entity = trail });

        private void OnParkAutoLine(Entity trail) =>
            Trigger("parkAutoLine", new Request { Kind = RequestKind.ParkAutoLine, Entity = trail });

        private void OnParkClear(Entity trail) =>
            Trigger("parkClear", new Request { Kind = RequestKind.ParkClear, Entity = trail });

        private void OnSetTrailClosed(Entity trail, bool closed) =>
            Trigger("setTrailClosed", new Request { Kind = RequestKind.SetTrailClosed, Entity = trail, Bool = closed });

        private void OnSetTrailGround(Entity trail, int ground) =>
            Trigger("setTrailGround", new Request { Kind = RequestKind.SetTrailGround, Entity = trail, Int = ground });

        private void OnUndoTrail(Entity trail) =>
            Trigger("undoTrail", new Request { Kind = RequestKind.UndoTrail, Entity = trail });

        private void OnJoinLooseEnd(Entity trail) =>
            Trigger("joinLooseEnd", new Request { Kind = RequestKind.JoinLooseEnd, Entity = trail });

        private void OnEditLift(Entity lift, Entity top) =>
            Trigger("editLift", new Request { Kind = RequestKind.EditLift, Entity = lift, Entity2 = top });

        private void OnDeleteLift(Entity lift, Entity top) =>
            Trigger("deleteLift", new Request { Kind = RequestKind.DeleteLift, Entity = lift, Entity2 = top });

        /// <summary>editLift: the lift tool on the row's lift type (null for an untyped or mixed row: any type), as the lift-line
        /// tile opens it (ApplyLaunch), then the camera as focusLift. A tool that is already open keeps its line when the type matches
        /// (TryActivate). The row is the census row (id, top), a stale top falls back to the id alone (as ApplyFocusLift).</summary>
        private void ApplyEditLift(Entity id, Entity top, string source)
        {
            if (m_LiftLineTool == null || !m_LiftLineTool.Usable)
            {
                Mod.Log.Info($"Hub [editLift] {SkiLog.Ent(id)} refused: the lift tool is {(m_LiftLineTool == null ? "missing" : "not usable (not armed, or disabled after an exception)")} ({source})");
                LastTriggerText = $"editLift {SkiLog.Ent(id)}: no lift tool";
                return;
            }
            bool found = m_Census.TryGetRow(id, top, out LiftCensus.Row row);
            if (!found && top != Entity.Null)
                found = m_Census.TryGetRow(id, Entity.Null, out row);
            LiftTypeDef type = found ? EditToolType(row.Type, row.Mixed) : null;
            bool opened = m_LiftLineTool.TryActivate("hub edit" + SourceSuffix(source), type);
            Mod.Log.Info($"Hub [editLift] {SkiLog.Ent(id)} (top {SkiLog.Ent(top)}{(found ? "" : ", no census row")}) -> lift tool (type {type?.Id ?? "any"}) " +
                         $"ok={opened} ({source})");
            if (!opened)
            {
                LastTriggerText = $"editLift {SkiLog.Ent(id)}: lift tool refused";
                return;
            }
            ApplyFocusLift(id, top, source);   // the gap while a section is missing, else the whole lift (one more [focus] line)
            LastTriggerText = $"editLift {SkiLog.Ent(id)}: lift tool (type {type?.Id ?? "any"})";
        }

        /// <summary>The lift type the Edit opens the tool with: the row's type, or null (any) when the row is untyped or mixed.</summary>
        internal static LiftTypeDef EditToolType(byte type, bool mixed) => mixed || type == LiftCensus.NoType ? null : SkiCatalog.LiftByIndex(type);

        /// <summary>"click +X ms, N frame(s)": from the trigger's arrival (Trigger stamps it) to now. A dev-tab request has no stamp.</summary>
        private static string SinceClick(in Request r) =>
            r.Frame <= 0 ? "no click stamp"
                : FormattableString.Invariant($"click +{(UnityEngine.Time.realtimeSinceStartup - r.At) * 1000f:F1} ms, {UnityEngine.Time.frameCount - r.Frame} frame(s)");

        // The park On / Off click is watched until the run row the hub pushes shows it (the row's Edit appears with park On). One line per
        // click: the frames and ms the player waited and the stats rebuild that carried it (budget: StatsWarmRules.TrailEditNow).
        private Entity m_ParkWatch = Entity.Null;
        private bool m_ParkWatchOn;
        private float m_ParkWatchAt;
        private int m_ParkWatchFrame, m_ParkWatchRevision = int.MinValue;
        private const float ParkWatchGiveUpS = 10f;

        private void WatchParkRow(in Request r)
        {
            m_ParkWatch = r.Entity;
            m_ParkWatchOn = r.Bool;
            m_ParkWatchAt = r.Frame > 0 ? r.At : UnityEngine.Time.realtimeSinceStartup;
            m_ParkWatchFrame = r.Frame > 0 ? r.Frame : UnityEngine.Time.frameCount;
            m_ParkWatchRevision = int.MinValue;
        }

        /// <summary>PushPanelData, after the runs push: per new runs revision, the watched row's park flag (a scan of the rows, while watched only).</summary>
        private void CheckParkWatch()
        {
            if (m_ParkWatch == Entity.Null || m_Stats.RunsRevision == m_ParkWatchRevision)
                return;
            m_ParkWatchRevision = m_Stats.RunsRevision;
            float waited = UnityEngine.Time.realtimeSinceStartup - m_ParkWatchAt;
            int frames = UnityEngine.Time.frameCount - m_ParkWatchFrame;
            for (int i = 0; i < m_Stats.RunCount; i++)
            {
                RunStats row = m_Stats.GetRun(i);
                if (row.Entity != m_ParkWatch || row.Park != m_ParkWatchOn)
                    continue;
                Mod.Log.Info(FormattableString.Invariant($"Hub [park] row shows park {(m_ParkWatchOn ? "On" : "Off")} on {SkiLog.Ent(m_ParkWatch)}: ") +
                             FormattableString.Invariant($"click +{waited * 1000f:F1} ms, {frames} frame(s) (stats rebuild '{m_Stats.LastRebuildWhy}', runs push ") +
                             $"{(m_Runs.active ? "sent" : "not observed")})");
                m_ParkWatch = Entity.Null;
                return;
            }
            if (waited > ParkWatchGiveUpS)
            {
                Mod.Log.Info(FormattableString.Invariant($"Hub [park] row still not park {(m_ParkWatchOn ? "On" : "Off")} on {SkiLog.Ent(m_ParkWatch)} ") +
                             FormattableString.Invariant($"{waited:F1} s after the click (refused, or the row is gone): watch dropped"));
                m_ParkWatch = Entity.Null;
            }
        }

        /// <summary>Opens the trail tool's park mode on <paramref name="r"/>'s trail and frames it (the park Edit, and park On).</summary>
        private void OpenParkTool(TrailStrokeToolSystem tool, in Request r, string why, string what)
        {
            ApplyDrawToTool();
            string opened = tool.ActivatePark(r.Entity, why);
            m_DrawBowl = false;
            ApplyFocusRun(r.Entity, r.Source);
            Mod.Log.Info($"Hub [trail] {what} {SkiLog.Ent(r.Entity)} -> {opened} ({r.Source}; {SinceClick(r)})");
            LastTriggerText = $"{what} {SkiLog.Ent(r.Entity)}: {opened}";
            PushDrawRun();
        }

        private void ApplyTrailRequest(Request r)
        {
            TrailSystem trails = Trails;
            string source = "hub row" + SourceSuffix(r.Source);
            if (trails == null || !trails.IsLiveTrail(r.Entity))
            {
                Mod.Log.Info($"Hub [trail] {r.Kind} refused — {SkiLog.Ent(r.Entity)} is not a live trail ({r.Source})");
                LastTriggerText = $"{r.Kind} {SkiLog.Ent(r.Entity)}: not a live trail";
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(r.Entity);
            switch (r.Kind)
            {
                case RequestKind.SetTrailFeature:
                {
                    if (t.m_Kind != TrailRules.TrailGroomed && t.m_Kind != TrailRules.TrailCatTrack)
                    {
                        LastTriggerText = $"trail feature {SkiLog.Ent(r.Entity)}: kind {t.m_Kind} carries none";
                        Mod.Log.Info($"Hub [trail] feature 0x{r.Int:X} on {SkiLog.Ent(r.Entity)} refused — kind {t.m_Kind} carries no features ({r.Source})");
                        return;
                    }
                    trails.RequestFeatures(r.Entity, TrailSystem.KeepKind, r.Int, r.Bool ? r.Int : 0, source);
                    Mod.Log.Info($"Hub [trail] feature 0x{r.Int:X} {(r.Bool ? "on" : "off")} on {SkiLog.Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"trail feature 0x{r.Int:X} {r.Bool} {SkiLog.Ent(r.Entity)}: queued";
                    break;
                }
                case RequestKind.SetTrailSigns:
                {
                    if (!TrailSignRules.Signed(t.m_Kind))
                    {
                        LastTriggerText = $"trail signs {SkiLog.Ent(r.Entity)}: kind {t.m_Kind} carries none";
                        Mod.Log.Info($"Hub [trail] signs on {SkiLog.Ent(r.Entity)} refused: kind {t.m_Kind} carries no signs ({r.Source})");
                        return;
                    }
                    trails.RequestFeatures(r.Entity, TrailSystem.KeepKind, TrailRules.FlagSignsOff, r.Bool ? 0 : TrailRules.FlagSignsOff, source);
                    Mod.Log.Info($"Hub [trail] signs {(r.Bool ? "on" : "off")} on {SkiLog.Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"trail signs {r.Bool} {SkiLog.Ent(r.Entity)}: queued";
                    break;
                }
                case RequestKind.SetTrailPark:
                case RequestKind.ParkAutoLine:
                case RequestKind.ParkClear:
                {
                    if (!TerrainParkRules.ParkKind(t.m_Kind) && (r.Kind != RequestKind.SetTrailPark || r.Bool))
                    {
                        LastTriggerText = $"{r.Kind} {SkiLog.Ent(r.Entity)}: kind {t.m_Kind} is not groomed";
                        Mod.Log.Info($"Hub [trail] {r.Kind} on {SkiLog.Ent(r.Entity)} refused: only a groomed trail can be a terrain park ({r.Source})");
                        return;
                    }
                    TrailSystem.ParkAction action = r.Kind == RequestKind.ParkAutoLine ? TrailSystem.ParkAction.Auto
                        : r.Kind == RequestKind.ParkClear ? TrailSystem.ParkAction.Clear
                        : r.Bool ? TrailSystem.ParkAction.On : TrailSystem.ParkAction.Off;
                    trails.RequestPark(r.Entity, action, source);
                    Mod.Log.Info($"Hub [trail] park {action} on {SkiLog.Ent(r.Entity)}: queued ({r.Source}; {SinceClick(r)})");
                    if (action == TrailSystem.ParkAction.On || action == TrailSystem.ParkAction.Off)
                        WatchParkRow(r);
                    LastTriggerText = $"park {action} {SkiLog.Ent(r.Entity)}: queued";
                    // Park On opens the park tools on that trail at once (the player turns a park on to place features; no wait for the
                    // row's Edit). Park Off closes them when they are open on that trail.
                    TrailStrokeToolSystem parkTool = TrailTool;
                    if (action == TrailSystem.ParkAction.On && parkTool != null && !(parkTool.Active && parkTool.ParkTarget == r.Entity))
                        OpenParkTool(parkTool, r, "hub park on" + SourceSuffix(r.Source), "park on");
                    else if (action == TrailSystem.ParkAction.Off && parkTool != null && parkTool.Active && parkTool.ParkTarget == r.Entity)
                    {
                        parkTool.Deactivate(source);
                        Mod.Log.Info($"Hub [trail] park off {SkiLog.Ent(r.Entity)}: park tools closed ({r.Source})");
                        PushDrawRun();
                    }
                    break;
                }
                case RequestKind.EditParkFeatures:
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    if (tool == null)
                    {
                        LastTriggerText = $"editParkFeatures {SkiLog.Ent(r.Entity)}: no trail tool";
                        return;
                    }
                    if (!TerrainParkRules.ParkKind(t.m_Kind))
                    {
                        LastTriggerText = $"editParkFeatures {SkiLog.Ent(r.Entity)}: kind {t.m_Kind} is not groomed";
                        return;
                    }
                    if (tool.Active && tool.ParkTarget == r.Entity)
                    {
                        tool.Deactivate(source);   // the button is a toggle, like Edit
                        LastTriggerText = $"editParkFeatures {SkiLog.Ent(r.Entity)}: tool closed";
                        PushDrawRun();
                        return;
                    }
                    OpenParkTool(tool, r, "hub park" + SourceSuffix(r.Source), "edit features");
                    break;
                }
                case RequestKind.SetTrailClosed:
                {
                    bool now = TrailRules.PlayerClosed(t.m_Flags);
                    if (now == r.Bool)
                    {
                        LastTriggerText = $"setTrailClosed {SkiLog.Ent(r.Entity)} {r.Bool}: already";
                        Mod.Log.Info($"Hub [trail] closed {r.Bool} on {SkiLog.Ent(r.Entity)}: nothing to do, already {(now ? "closed" : "open")} ({r.Source})");
                        return;
                    }
                    trails.RequestClosed(r.Entity, r.Bool, source);
                    Mod.Log.Info($"Hub [trail] closed {r.Bool} on {SkiLog.Ent(r.Entity)}: queued (FlagClosed, flags 0x{t.m_Flags:X}) ({r.Source})");
                    LastTriggerText = $"setTrailClosed {SkiLog.Ent(r.Entity)} {r.Bool}: queued";
                    break;
                }
                case RequestKind.SetTrailGround:
                {
                    string what = r.Int >= 0 && r.Int <= (int)TrailGround.DigOnly ? trails.RequestGround(r.Entity, (TrailGround)r.Int, source) : "refused: no such value";
                    Mod.Log.Info($"Hub [trail] ground {r.Int} on {SkiLog.Ent(r.Entity)}: {what} ({r.Source})");
                    LastTriggerText = $"setTrailGround {SkiLog.Ent(r.Entity)} {r.Int}: {what}";
                    break;
                }
                case RequestKind.UndoTrail:
                {
                    bool can = trails.UndoIsOf(r.Entity);
                    if (can)
                        trails.RequestUndo(source, trails.UndoTop - 1);   // that step only
                    Mod.Log.Info($"Hub [trail] undo on {SkiLog.Ent(r.Entity)}: {(can ? "queued" : "refused, the last step is another trail's")} ({r.Source})");
                    LastTriggerText = $"undoTrail {SkiLog.Ent(r.Entity)}: {(can ? "queued" : "refused")}";
                    break;
                }
                case RequestKind.JoinLooseEnd:
                {
                    trails.LooseEndsOf(r.Entity, out Entity top, out Entity bottom);
                    if (top == Entity.Null && bottom == Entity.Null)
                    {
                        LastTriggerText = $"joinLooseEnd {SkiLog.Ent(r.Entity)}: no loose end";
                        Mod.Log.Info($"Hub [trail] join loose end {SkiLog.Ent(r.Entity)}: nothing to do, no loose end another trail can take ({r.Source})");
                        return;
                    }
                    trails.RequestJoinLooseEnds(r.Entity, source);
                    Mod.Log.Info($"Hub [trail] join loose end {SkiLog.Ent(r.Entity)}: queued (top -> {SkiLog.Ent(top)}, bottom -> {SkiLog.Ent(bottom)}) ({r.Source})");
                    LastTriggerText = $"joinLooseEnd {SkiLog.Ent(r.Entity)}: queued";
                    break;
                }
                case RequestKind.DeleteTrail:
                    trails.RequestDelete(r.Entity, source);
                    Mod.Log.Info($"Hub [trail] delete {SkiLog.Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"deleteTrail {SkiLog.Ent(r.Entity)}: queued";
                    break;
                case RequestKind.EditTrail:
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    if (tool == null)
                    {
                        LastTriggerText = $"editTrail {SkiLog.Ent(r.Entity)}: no trail tool";
                        return;
                    }
                    bool bowl = t.m_Kind == TrailRules.TrailBowl;
                    // from park mode, or with another trail or bowl picked, Edit switches to this one
                    if (tool.Active && tool.AreaMode == bowl && !tool.ParkMode && tool.Picked == r.Entity)
                    {
                        tool.Deactivate(source);   // the Edit button is a toggle, like the tile
                        LastTriggerText = $"editTrail {SkiLog.Ent(r.Entity)}: tool closed";
                        PushDrawRun();
                        return;
                    }
                    ApplyDrawToTool();
                    string why = "hub edit" + SourceSuffix(r.Source);
                    tool.DropKeptForTiles(why);   // the player wants this trail now, not the pending one from before a map tile purchase
                    string opened = bowl ? tool.ActivateArea(0f, why) : tool.ActivateStroke(why);
                    tool.PickTrail(r.Entity, why);   // a trail shows its handles; the dock has the name and Delete of both
                    m_DrawBowl = bowl;
                    ApplyFocusRun(r.Entity, r.Source);
                    Mod.Log.Info($"Hub [trail] edit {SkiLog.Ent(r.Entity)} -> {opened} ({r.Source}; {SinceClick(r)})");
                    LastTriggerText = $"editTrail {SkiLog.Ent(r.Entity)}: {opened}";
                    PushDrawRun();
                    break;
                }
            }
        }
    }
}
