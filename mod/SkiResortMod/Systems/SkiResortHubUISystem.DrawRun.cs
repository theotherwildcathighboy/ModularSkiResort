// SkiResortHubUISystem.DrawRun.cs - the Trail tile and its option row (the Run tile: contract 33).
// Since 1.1 the strip's run tile (id runGroomed, kept for gate R16 and the saved tile order) opens THE trail tool (TrailStrokeToolSystem):
// a stroke draws a trail, the bowl brush paints a bowl, and the tool's own handles edit, delete (right click), undo (Ctrl+Z) and split, join
// or cut (Shift). It never opens the vanilla area tool with a run prefab again, so no hub path paints a 1.0-style run area (the
// Run tile is retired; old runs meet the conversion card). The Cat track tile stays (CatTrackGradeToolSystem builds trail cat tracks).
// The option row (binding `drawRun`, bindings.ts DrawRun, contract 70): Trail | Bowl (the tool's mode), Groomed (the trail kind) and the
// Snow guns and Lights features as on / off (a trail's props follow the density option, TrailPropRules). They set the kind and flags the
// tool builds with (TrailStrokeToolSystem.Kind / Flags); a natural trail and a bowl carry no features (TrailRules.FeaturesOf).
// The retired tiles (runNatural, runSnowmaking, runNight) stay in the catalog table (gate R16) but are not sent.
// Contract 93: the row moved into the hub's build dock and gained Signs (a new trail's FlagSignsOff, on by default as
// before) and the Park mode's map pick: setDrawRun "park" 1 opens the tool waiting for a groomed trail (TrailStrokeToolSystem.ParkPick.cs),
// 0 returns to the stroke. The struct carries the pick state and the picked trail (entity and name) for the dock.
// Contract 98: a released stroke stays pending until Create (TrailStrokeToolSystem.Pending.cs). The struct carries pending (a trail
// waits) and pendingBlock (why Create is off: a TrailRules refusal key or "REFUSE_MONEY"; "" = it may go); setDrawRun "create" / "cancel"
// (value ignored) are the dock's Create and Cancel cells.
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
            public bool Park;      // contract 90: the tool is in park mode (Edit features); ParkPick = the palette index
            public int ParkPick;
            public bool Signs;           // contract 93: a new trail gets its signs (FlagSignsOff clear)
            public bool ParkPicking;     // contract 93: park mode, waiting for a click on a groomed trail
            public Entity ParkTrail;     // contract 93: the park mode's trail (Entity.Null while picking or off)
            public string ParkTrailName;
            public bool Pending;          // contract 98: a drawn trail waits for Create
            public string PendingBlock;   // contract 98: why Create is off ("" = it may go)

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
                writer.PropertyName("parkPicking");
                writer.Write(ParkPicking);
                writer.PropertyName("parkTrail");
                UnityWriters.Write(writer, ParkTrail);
                writer.PropertyName("parkTrailName");
                writer.Write(ParkTrailName ?? "");
                writer.PropertyName("pending");
                writer.Write(Pending);
                writer.PropertyName("pendingBlock");
                writer.Write(PendingBlock ?? "");
                writer.TypeEnd();
            }

            public bool Equals(HubDrawRun o) =>
                Active == o.Active && Bowl == o.Bowl && Groomed == o.Groomed && Guns == o.Guns && Lights == o.Lights && Park == o.Park &&
                ParkPick == o.ParkPick && Signs == o.Signs && ParkPicking == o.ParkPicking && ParkTrail == o.ParkTrail &&
                ParkTrailName == o.ParkTrailName && Pending == o.Pending && PendingBlock == o.PendingBlock;
            public override bool Equals(object obj) => obj is HubDrawRun o && Equals(o);
            public override int GetHashCode() => (Active ? 1 : 0) | (Bowl ? 2 : 0) | (Groomed ? 4 : 0) | (Guns ? 8 : 0) | (Lights ? 16 : 0);
        }

        private const string RunItemId = "runGroomed", NaturalItemId = "runNatural";

        private ValueBinding<HubDrawRun> m_DrawRunBinding;
        private bool m_DrawGroomed = true, m_DrawGuns, m_DrawLights, m_DrawBowl, m_DrawSigns = true;
        private Entity m_ParkNameOf = Entity.Null;   // the trail m_ParkName belongs to (RunName walks the run list: once per trail)
        private string m_ParkName = "";
        private TrailStrokeToolSystem m_TrailTool;
        private TrailSystem m_TrailSystem;

        /// <summary>The trail tool and the trail system (Mod.cs registers both; null-safe when either is missing).</summary>
        private TrailStrokeToolSystem TrailTool => m_TrailTool ?? (m_TrailTool = World.GetExistingSystemManaged<TrailStrokeToolSystem>());
        private TrailSystem Trails => m_TrailSystem ?? (m_TrailSystem = World.GetExistingSystemManaged<TrailSystem>());

        /// <summary>A tile the strip no longer shows: the Trail tile draws both looks, and snowmaking or lights are its options.</summary>
        private static bool IsRetiredRunItem(string id) => id == NaturalItemId || id == "runSnowmaking" || id == "runNight";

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
            if (m_DrawGroomed && m_DrawGuns)
                flags |= TrailRules.FlagSnowmaking;
            if (m_DrawGroomed && m_DrawLights)
                flags |= TrailRules.FlagLights;
            flags &= ~TrailRules.FlagSignsOff;
            if (!m_DrawSigns)
                flags |= TrailRules.FlagSignsOff;
            tool.Flags = flags;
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
            bool bowl = m_DrawBowl;
            string why = "hub tile " + id + SourceSuffix(source);
            string r = bowl ? tool.ActivateArea(0f, why) : tool.ActivateStroke(why);
            Mod.Log.Info($"Hub [launch] {id} -> {r} (kind {tool.Kind}, flags 0x{tool.Flags:X}) ({source})");
            LastTriggerText = $"launch {id}: {r}";
            PushDrawRun();
        }

        private void PushDrawRun()
        {
            bool active = DrawRowActive;
            if (active)
                m_DrawBowl = m_TrailTool.AreaMode;   // the toggle key cycles the mode too (TrailHotkeySystem): the row follows the tool
            Entity parkTrail = active ? m_TrailTool.ParkTarget : Entity.Null;
            if (parkTrail != m_ParkNameOf)
            {
                m_ParkNameOf = parkTrail;
                m_ParkName = parkTrail == Entity.Null ? "" : RunName(parkTrail);
            }
            m_DrawRunBinding?.Update(new HubDrawRun
            {
                Active = active,
                Bowl = m_DrawBowl,
                Groomed = m_DrawGroomed,
                Guns = m_DrawGuns,
                Lights = m_DrawLights,
                // the park mode while it waits for its trail pick is park mode too (the dock shows Park lit)
                Park = active && (m_TrailTool.ParkMode || m_TrailTool.ParkPicking),
                ParkPick = TrailTool?.ParkPick ?? 0,
                Signs = m_DrawSigns,
                ParkPicking = active && m_TrailTool.ParkPicking,
                ParkTrail = parkTrail,
                ParkTrailName = m_ParkName,
                Pending = active && m_TrailTool.HasPending,
                PendingBlock = active && m_TrailTool.HasPending ? m_TrailTool.PendingBlock ?? "" : "",
            });
        }

        /// <summary>setDrawRun(key, value), 0 / 1: "groomed", "guns", "lights", "signs" (the tool builds with them from its next stroke), "bowl"
        /// (the tool's mode; switches the open tool) and "park" (1 = the park mode's map pick, opening the tool if needed; 0 = back to the
        /// stroke), "create" / "cancel" (contract 98: the pending trail; the value is ignored).</summary>
        private void ApplyDrawRun(string key, int value, string source)
        {
            bool on = value != 0;
            switch (key)
            {
                case "groomed":
                    m_DrawGroomed = on;
                    break;
                case "guns":
                    m_DrawGuns = on;
                    break;
                case "lights":
                    m_DrawLights = on;
                    break;
                case "signs":
                    m_DrawSigns = on;
                    break;
                case "park":
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    string why = "hub dock" + SourceSuffix(source);
                    string r;
                    if (tool == null)
                        r = "no trail tool";
                    else if (on)
                    {
                        ApplyDrawToTool();
                        r = tool.BeginParkPick(why);
                        m_DrawBowl = false;
                    }
                    else
                        r = TrailToolActive && (m_TrailTool.ParkMode || m_TrailTool.ParkPicking) ? m_TrailTool.ActivateStroke(why) : "not in park mode";
                    Mod.Log.Info($"Hub [draw] park = {value} -> {r} ({source})");
                    LastTriggerText = $"setDrawRun {key} {value}: {r}";
                    PushDrawRun();
                    return;
                }
                case "bowl":
                    m_DrawBowl = on;
                    if (TrailToolActive && m_TrailTool.AreaMode != on)
                    {
                        string why = "hub row" + SourceSuffix(source);
                        if (on)
                            m_TrailTool.ActivateArea(0f, why);
                        else
                            m_TrailTool.ActivateStroke(why);
                    }
                    break;
                case "create":   // contract 98: the dock's Create cell (the Build key creates through TrailHotkeySystem)
                case "cancel":   // contract 98: the dock's Cancel cell
                {
                    TrailStrokeToolSystem tool = TrailTool;
                    string why = "hub dock" + SourceSuffix(source);
                    string r = tool == null ? "no trail tool" : key == "create" ? tool.CreatePending(why) : tool.CancelPending(why);
                    Mod.Log.Info($"Hub [draw] {key} -> {r} ({source})");
                    LastTriggerText = $"setDrawRun {key}: {r}";
                    PushDrawRun();
                    return;
                }
                case "parkPick":   // contract 90: the palette pick of the park mode
                    TrailTool?.SetParkPick(value, "hub row" + SourceSuffix(source));
                    LastTriggerText = $"setDrawRun {key} {value}";
                    PushDrawRun();
                    return;
                default:
                    LastTriggerText = $"setDrawRun {key}: unknown key";
                    return;
            }
            ApplyDrawToTool();
            Mod.Log.Info($"Hub [draw] {key} = {value}: groomed {m_DrawGroomed}, guns {m_DrawGuns}, lights {m_DrawLights}, signs {m_DrawSigns}, bowl {m_DrawBowl} ({source})");
            LastTriggerText = $"setDrawRun {key} {value}";
            PushDrawRun();
        }

        /// <summary>The sliders a run area drawn this frame starts with (SkiRunBindTriggerSystem, SkiRunTooltipSystem). The hub
        /// never opens the area tool with a run prefab, so no hub row seeds an area run: always false.</summary>
        internal bool TryGetDrawSeed(out int gunM, out int lightM)
        {
            gunM = lightM = RunPropPlacerRules.SpacingOff;
            return false;
        }
    }
}
