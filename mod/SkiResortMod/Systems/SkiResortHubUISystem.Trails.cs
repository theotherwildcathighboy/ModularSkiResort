// SkiResortHubUISystem.Trails.cs - the Runs view's trail rows (1.1 T6, contract 70). A picked trail's context area: Edit (opens the trail
// tool in the trail's mode and flies to it; the tool's handles do the editing), the trash (TrailSystem.RequestDelete: refunded, undoable)
// and Snow guns / Lights as on / off (TrailSystem.RequestFeatures with KeepKind: the one-time step is billed there, the props follow).
// Groomed stays setRunGroomed (SkiRunReemitSystem already routes a trail to TrailSystem.RequestGroomed). A cat track keeps deleteCatTrack
// (CatTrackGradeToolSystem routes a trail cat track to TrailSystem itself).
// 1.1 T7 (contract 71): Signs on / off sets the trail's FlagSignsOff through the same RequestFeatures (free, undoable, any corridor kind;
// TrailSignSystem re-plans from the flag).
// Every request is queued: TrailSystem applies it at its PostTool update, so no Deleted tag is added from UIUpdate (gate UIPHASEDEL).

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

        private void ApplyTrailRequest(Request r)
        {
            TrailSystem trails = Trails;
            string source = "hub row" + SourceSuffix(r.Source);
            if (trails == null || !trails.IsLiveTrail(r.Entity))
            {
                Mod.Log.Info($"Hub [trail] {r.Kind} refused — {Ent(r.Entity)} is not a live trail ({r.Source})");
                LastTriggerText = $"{r.Kind} {Ent(r.Entity)}: not a live trail";
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(r.Entity);
            switch (r.Kind)
            {
                case RequestKind.SetTrailFeature:
                {
                    if (t.m_Kind != TrailRules.TrailGroomed && t.m_Kind != TrailRules.TrailCatTrack)
                    {
                        LastTriggerText = $"trail feature {Ent(r.Entity)}: kind {t.m_Kind} carries none";
                        Mod.Log.Info($"Hub [trail] feature 0x{r.Int:X} on {Ent(r.Entity)} refused — kind {t.m_Kind} carries no features ({r.Source})");
                        return;
                    }
                    trails.RequestFeatures(r.Entity, TrailSystem.KeepKind, r.Int, r.Bool ? r.Int : 0, source);
                    Mod.Log.Info($"Hub [trail] feature 0x{r.Int:X} {(r.Bool ? "on" : "off")} on {Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"trail feature 0x{r.Int:X} {r.Bool} {Ent(r.Entity)}: queued";
                    break;
                }
                case RequestKind.SetTrailSigns:
                {
                    if (!TrailSignRules.Signed(t.m_Kind))
                    {
                        LastTriggerText = $"trail signs {Ent(r.Entity)}: kind {t.m_Kind} carries none";
                        Mod.Log.Info($"Hub [trail] signs on {Ent(r.Entity)} refused: kind {t.m_Kind} carries no signs ({r.Source})");
                        return;
                    }
                    trails.RequestFeatures(r.Entity, TrailSystem.KeepKind, TrailRules.FlagSignsOff, r.Bool ? 0 : TrailRules.FlagSignsOff, source);
                    Mod.Log.Info($"Hub [trail] signs {(r.Bool ? "on" : "off")} on {Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"trail signs {r.Bool} {Ent(r.Entity)}: queued";
                    break;
                }
                case RequestKind.DeleteTrail:
                    trails.RequestDelete(r.Entity, source);
                    Mod.Log.Info($"Hub [trail] delete {Ent(r.Entity)}: queued ({r.Source})");
                    LastTriggerText = $"deleteTrail {Ent(r.Entity)}: queued";
                    break;
                case RequestKind.EditTrail:
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    if (tool == null)
                    {
                        LastTriggerText = $"editTrail {Ent(r.Entity)}: no trail tool";
                        return;
                    }
                    bool bowl = t.m_Kind == TrailRules.TrailBowl;
                    if (tool.Active && tool.AreaMode == bowl)
                    {
                        tool.Deactivate(source);   // the Edit button is a toggle, like the tile
                        LastTriggerText = $"editTrail {Ent(r.Entity)}: tool closed";
                        PushDrawRun();
                        return;
                    }
                    ApplyDrawToTool();
                    string why = "hub edit" + SourceSuffix(r.Source);
                    string opened = bowl ? tool.ActivateArea(0f, why) : tool.ActivateStroke(why);
                    m_DrawBowl = bowl;
                    ApplyFocusRun(r.Entity, r.Source);   // fly to it: the handles show under the cursor
                    Mod.Log.Info($"Hub [trail] edit {Ent(r.Entity)} -> {opened} ({r.Source})");
                    LastTriggerText = $"editTrail {Ent(r.Entity)}: {opened}";
                    PushDrawRun();
                    break;
                }
            }
        }
    }
}
