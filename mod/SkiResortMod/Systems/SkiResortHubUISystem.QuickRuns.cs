// The hub's side of the Resort Planner tool (code name Quick runs).
// It has the `quickRuns` value binding (bindings.ts QuickRunsState, written here from the tool's fields). The two triggers are
// quickRunsToggle (open / close, the glade toggle's pattern) and quickRunsSet(key, value) (every knob, button and tree setting:
// QuickRunsToolSystem.HubSet). The system pushes the binding only while the panel observes it, when the tool's HubRevision,
// availability or activity moved (the ArrayPush idea for one struct).
// Resort Planner v2 (stage A, task A7): while a plan is showing, its pods, lifts and summary (pods, planLifts, plan). Every one is empty or
// zero without a plan, so a Region step writes the same binding as before plus those empty fields.
// The `sheet` field of the binding (written inside WriteQuickRuns, rule R2: the plan sheet's rows, the lift queue's
// progress, the lifts total, a notice) and the quickLiftsAct(action, key) trigger (buildAll, build, stop, clear: ResortLiftBuildSystem.HubAct).
// The rows come from the sheet, not from the planner's preview, so they stay after the run build and with the tool closed.
// The Lifts / Mix / Way home knobs are gone (mix, liftsKnob, home, the lift row's
// wantedKey, the plan's pods). The trail counts are pistes only, and the cat tracks have their own (tracks, the pod's tracks, the plan's
// trackKm): QuickTotals counts a cat track as a green run, so QuickRunsShown counts again. The band counts (count, euGreen, the
// tooltip's mix line) are pistes only too, as on the plan cards. A lift row says how it builds (flagged,
// waits, overLimitTowers). A sheet row carries the same two and the over-limit tower of a built line.
// Engine notes: EngineNotes/SkiResortHubUISystem.md (Quick runs)

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    /// <summary>What the hub and the tooltip count for the runs-first plans: pistes and cat tracks apart, and per group. QuickTotals
    /// (QuickRunsRules.Sum) counts a cat track as a green run, because its rated band is Green by rule. The band counts here
    /// (Count, PodCount, EuGreen) leave it out, as the plan cards do. Read on the main thread, from the published result and the tool's enabled flags.</summary>
    internal sealed class QuickRunsShown
    {
        public int Pistes, PistesOn, Tracks, TracksOn;
        public readonly int[] Count = new int[5];   // enabled trails by SlopeBand, without cat tracks
        public float TrackKm;                       // all cat tracks of the plan, in km
        public bool Variety;                        // green, blue and black or double black among the enabled pistes
        public int[] PodPistes = new int[0], PodPistesOn = new int[0], PodTracks = new int[0];
        public int[] PodTracksOn = new int[0];      // the group's switched-on tracks, the hub row's track count (the meaning of its band counts)
        public int[][] PodCount = new int[0][];     // per group: enabled trails by SlopeBand, a cat track as Green
        public int EuGreen;                         // of Count[Green]: shown green in European grading (crux under 15 %)
        public int[] PodEuGreen = new int[0];       // the same per group

        public static QuickRunsShown Of(QuickRunsToolSystem t)
        {
            var s = new QuickRunsShown();
            AutoPlanResult r = t.Result;
            if (r == null)
                return s;
            ResortPlan plan = t.Plan;
            int pods = plan != null ? plan.Pods.Length : 0;
            s.PodPistes = new int[pods];
            s.PodPistesOn = new int[pods];
            s.PodTracks = new int[pods];
            s.PodTracksOn = new int[pods];
            s.PodCount = new int[pods][];
            s.PodEuGreen = new int[pods];
            for (int p = 0; p < pods; p++)
                s.PodCount[p] = new int[5];
            var pisteCount = new int[5];
            for (int i = 0; i < r.Runs.Count; i++)
            {
                AutoRun run = r.Runs[i];
                if (run == null || !t.MakesTrail(i))
                    continue;   // too short for a trail: it is not built
                bool track = RunFeatures.FromKind((int)run.Kind).IsCatTrack;
                bool on = t.IsEnabled(i);
                int band = (int)run.Band;
                int pod = plan != null && i < plan.RunPod.Length ? plan.RunPod[i] : -1;
                bool inPod = pod >= 0 && pod < pods;
                if (track)
                {
                    s.Tracks++;
                    s.TrackKm += run.LengthM / 1000f;
                    if (on)
                        s.TracksOn++;
                    if (inPod)
                        s.PodTracks[pod]++;     // all of the group's tracks, switched on or not (the tooltip's group line, with PodPistes)
                    if (inPod && on)
                        s.PodTracksOn[pod]++;   // the hub row: switched on, as its band counts
                }
                else
                {
                    s.Pistes++;
                    if (inPod)
                        s.PodPistes[pod]++;
                    if (on)
                    {
                        s.PistesOn++;
                        if (inPod)
                            s.PodPistesOn[pod]++;
                        if (band >= 0 && band < 5)
                            pisteCount[band]++;   // Variety: pistes only (a cat track never counts in the score's variety)
                    }
                }
                if (!on || track)
                    continue;
                if (band >= 0 && band < 5)
                {
                    s.Count[band]++;
                    if (inPod)
                        s.PodCount[pod][band]++;
                    if (band == (int)SlopeBand.Green && DisplayUnits.EuClassOf(band, run.RatingGrade * 100f) == EuClass.Green)
                    {
                        s.EuGreen++;
                        if (inPod)
                            s.PodEuGreen[pod]++;
                    }
                }
            }
            s.Variety = pisteCount[(int)SlopeBand.Green] > 0 && pisteCount[(int)SlopeBand.Blue] > 0 &&
                        pisteCount[(int)SlopeBand.Black] + pisteCount[(int)SlopeBand.DoubleBlack] > 0;
            return s;
        }
    }

    public sealed partial class SkiResortHubUISystem
    {
        private QuickRunsToolSystem m_QuickRunsTool;
        private ResortLiftBuildSystem m_LiftBuild;   // the plan sheet and the lift build queue (resolved lazily, GetExisting)
        private RawValueBinding m_QuickRuns;
        private int m_QuickRunsKey = int.MinValue;
        private int m_LiftsSheetRev = -1, m_LiftsQueueRev = -1;
        private bool m_LiftsNotice;
        private int m_ChoicesShort = -1;                               // plans the city cannot pay (QuickRunsToolSystem.ChoicesShort)
        private bool m_LiftsSheetShown = true;                         // the sheet shows on the shown area (PlanSheetShownNow)
        private readonly List<Unity.Mathematics.float2> m_SheetSpots = new List<Unity.Mathematics.float2>();
        private bool m_QuickRunsWasActive;

        private void OnQuickRunsToggle() => Trigger("quickRunsToggle", new Request { Kind = RequestKind.QuickRunsToggle });

        private void OnQuickRunsSet(string key, int value) =>
            Trigger("quickRunsSet", new Request { Kind = RequestKind.QuickRunsSet, Text = key, Int = value });

        /// <summary>The plan sheet's buttons. key: "buildAll", "build" (value = the row's key, a signed int), "stop", "clear".</summary>
        private void OnQuickLiftsAct(string action, int value) =>
            Trigger("quickLiftsAct", new Request { Kind = RequestKind.QuickLiftsAct, Text = action, Int = value });

        private ResortLiftBuildSystem LiftBuildSys()
        {
            if (m_LiftBuild == null)
                m_LiftBuild = World.GetExistingSystemManaged<ResortLiftBuildSystem>();
            return m_LiftBuild;
        }

        /// <summary>The plan sheet's four calls go to the lift build queue (ResortLiftBuildSystem.HubAct), which refuses with a notice and a
        /// log line when it cannot take the call. The Resort Planner tool with a scan, a preview or a build in progress blocks them (a lift
        /// build would take the tool from the planner and drop its preview).</summary>
        private void ApplyQuickLiftsAct(string action, int value, string source)
        {
            ResortLiftBuildSystem lb = LiftBuildSys();
            string what;
            if (lb == null)
                what = "refused: the lift build system does not exist";
            else
            {
                QuickRunsToolSystem t = m_QuickRunsTool;
                bool plannerBusy = t.Phase != QuickRunsToolSystem.ToolPhase.Region || t.Planting;
                what = lb.HubAct(action ?? "", unchecked((uint)value), plannerBusy);
            }
            Mod.Log.Info($"Hub [quickLifts] {action} {value} — {what} ({source})");
            LastTriggerText = $"quickLiftsAct({action}, {value}) → {what}";
        }

        /// <summary>The glade toggle's pattern: Deactivate when active, else TryActivate (which owns the gating and logs its refusal: the
        /// option off, not armed, disabled).</summary>
        private void ApplyQuickRunsToggle(string source)
        {
            if (m_QuickRunsTool.IsActive)
            {
                Mod.Log.Info($"Hub [quickRuns] toggle — deactivating the Quick runs tool ({source})");
                m_QuickRunsTool.Deactivate();
                LastTriggerText = "quickRunsToggle: off";
                return;
            }
            if (LiftBuildSys()?.HoldsPlanner == true)
            {
                LiftBuildSys().DropPlannerReturn();
                LastTriggerText = "quickRunsToggle: off (the lifts go on)";
                return;
            }
            bool ok = m_QuickRunsTool.TryActivate("hub" + SourceSuffix(source));
            Mod.Log.Info($"Hub [quickRuns] toggle — activate {(ok ? "ok" : "refused: " + m_QuickRunsTool.UnavailableReasonKey)} ({source})");
            LastTriggerText = $"quickRunsToggle: {(ok ? "on" : "refused: " + m_QuickRunsTool.UnavailableReasonKey)}";
        }

        private void ApplyQuickRunsSet(string key, int value, string source)
        {
            string what = m_QuickRunsTool.HubSet(key ?? "", value);
            Mod.Log.Info($"Hub [quickRuns] set {key}={value} — {what} ({source})");
            LastTriggerText = $"quickRunsSet({key}, {value}) → {what}";
        }

        /// <summary>PushPanelData: push when the tool's state moved or the binding was (re)subscribed.</summary>
        private void PushQuickRuns(bool resubscribed)
        {
            QuickRunsToolSystem t = m_QuickRunsTool;
            // The plan sheet and the lift queue move on their own revisions, and a notice ends by time.
            ResortLiftBuildSystem lb = LiftBuildSys();
            bool open = PlannerShown(t, lb);
            int key = t.HubRevision * 8 + (t.UnavailableReasonKey == null ? 1 : 0) + (open ? 2 : 0) + (t.CanPlanAround ? 4 : 0);
            int sheetRev = lb != null ? lb.Sheet.Revision : -1, queueRev = lb != null ? lb.QueueRevision : -1;
            bool notice = lb != null && lb.Notice != null;
            bool shown = PlanSheetShownNow(open, lb);   // a change of the shown area or of the sheet's area pushes too
            int choicesShort = t.ChoicesShort;                // the money moves without a tool revision
            if (!resubscribed && key == m_QuickRunsKey && choicesShort == m_ChoicesShort && sheetRev == m_LiftsSheetRev && queueRev == m_LiftsQueueRev && notice == m_LiftsNotice &&
                shown == m_LiftsSheetShown)
                return;
            m_LiftsSheetShown = shown;
            m_QuickRunsKey = key;
            m_ChoicesShort = choicesShort;
            m_LiftsSheetRev = sheetRev;
            m_LiftsQueueRev = queueRev;
            m_LiftsNotice = notice;
            m_QuickRuns.Update();
        }

        /// <summary>The hub shows the planner: it is the tool in hand, or its lift queue runs and gives the tool back to it.</summary>
        private static bool PlannerShown(QuickRunsToolSystem t, ResortLiftBuildSystem lb) => t.IsActive || lb?.HoldsPlanner == true;

        private static readonly string[] s_QuickPhaseNames = System.Enum.GetNames(typeof(QuickRunsToolSystem.ToolPhase));
        private static readonly string[] s_QuickRegionNames = System.Enum.GetNames(typeof(QuickRegionState));

        /// <summary>bindings.ts QuickRunsState (rule R2: these PropertyName literals are its fields).</summary>
        private void WriteQuickRuns(IJsonWriter writer)
        {
            QuickRunsToolSystem t = m_QuickRunsTool;
            string reason = t.UnavailableReasonKey;
            bool active = PlannerShown(t, LiftBuildSys());
            QuickRegionReadout ro = t.Readout;
            QuickTotals tot = t.Totals;
            AutoPlanKnobs k = t.Knobs;
            bool preview = t.HasPreview;
            writer.TypeBegin("SkiResortMod.QuickRunsState");
            writer.PropertyName("available");
            writer.Write(reason == null);
            writer.PropertyName("active");
            writer.Write(active);
            writer.PropertyName("reason");
            writer.Write(reason ?? "");
            writer.PropertyName("phase");
            writer.Write(s_QuickPhaseNames[(int)t.Phase]);
            writer.PropertyName("corners");
            writer.Write(t.Corners);
            // The Region step's "click a lift station" line is true only when the census knows a station. The census arms after the
            // tool opens, so this can flip without a hub revision. PushQuickRuns folds it into its key.
            writer.PropertyName("canPlanAround");
            writer.Write(t.CanPlanAround);
            writer.PropertyName("areaM2");
            writer.Write(SkiMath.Fin(ro.AreaM2));
            writer.PropertyName("maxAreaM2");
            writer.Write(t.MaxAreaM2);
            writer.PropertyName("verticalM");
            writer.Write(SkiMath.Fin(ro.VerticalM));
            writer.PropertyName("regionState");
            writer.Write(s_QuickRegionNames[(int)ro.State]);
            writer.PropertyName("progress");
            writer.Write(SkiMath.Fin(t.ScanProgress));
            writer.PropertyName("kinds");
            writer.Write((int)k.Kinds);
            writer.PropertyName("choiceEdited");
            writer.Write(t.ChoiceEdited);
            // The plans to pick from (QuickRunsToolSystem.Choices.cs): pistes alone are counted, and the price is lifts and trails together
            PlanChoice[] choices = t.Choices;
            int choicesShort = t.ChoicesShort;
            writer.PropertyName("choices");
            writer.ArrayBegin((uint)choices.Length);
            for (int i = 0; i < choices.Length; i++)
            {
                PlanChoice c = choices[i];
                writer.TypeBegin("SkiResortMod.QuickRunsChoice");
                writer.PropertyName("size");
                writer.Write((int)c.Size);
                writer.PropertyName("picked");
                writer.Write(i == t.PickedChoice);
                writer.PropertyName("lifts");
                writer.Write(c.LiftCount);
                writer.PropertyName("trails");
                writer.Write(c.Trails);
                writer.PropertyName("count");
                WriteInts(writer, c.Count, true);
                writer.PropertyName("euGreen");
                writer.Write(c.EuGreen);
                writer.PropertyName("price");
                writer.Write((int)System.Math.Min(t.ChoicePrice(i), int.MaxValue));
                writer.PropertyName("skiers");
                writer.Write((int)System.Math.Round(c.Skiers));
                writer.PropertyName("tooDear");
                writer.Write((choicesShort & (1 << i)) != 0);
                writer.PropertyName("waits");
                writer.Write(c.Waits);
                writer.PropertyName("map");
                writer.ArrayBegin((uint)c.Map.Length);
                for (int p = 0; p < c.Map.Length; p++)
                    writer.Write(c.Map[p]);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            // QuickRunsShown: runs, enabled and the band counts (count, euGreen) are pistes, tracks counts the cat tracks
            QuickRunsShown shown = preview ? QuickRunsShown.Of(t) : new QuickRunsShown();
            writer.PropertyName("runs");
            writer.Write(shown.Pistes);
            writer.PropertyName("enabled");
            writer.Write(shown.PistesOn);
            writer.PropertyName("tracks");
            writer.Write(shown.TracksOn);
            writer.PropertyName("count");
            WriteInts(writer, shown.Count, preview);
            writer.PropertyName("euGreen");
            writer.Write(preview ? shown.EuGreen : 0);
            writer.PropertyName("target");
            WriteInts(writer, tot.Target, preview);
            writer.PropertyName("fee");
            writer.Write(preview ? (int)System.Math.Min(tot.Fee, int.MaxValue) : 0);
            writer.PropertyName("skiers");
            writer.Write(preview ? (int)System.Math.Round(tot.SkiersPerDay) : 0);
            writer.PropertyName("variety");
            writer.Write(preview && shown.Variety);
            writer.PropertyName("status");
            writer.Write(t.Phase == QuickRunsToolSystem.ToolPhase.Region ? t.StatusKey ?? "" : "");
            writer.PropertyName("warnings");
            IReadOnlyList<string> warn = t.WarningKeys;
            writer.ArrayBegin((uint)warn.Count);
            for (int i = 0; i < warn.Count; i++)
                writer.Write(warn[i]);
            writer.ArrayEnd();
            // The N of QUICK_WARN[NoSignSome] ("N of M runs", M = enabled)
            writer.PropertyName("unbound");
            writer.Write(preview ? t.UnboundPistes : 0);
            writer.PropertyName("clusters");
            AutoPlanResult r = t.Result;
            int clusters = preview ? r.Clusters.Count : 0;
            writer.ArrayBegin((uint)clusters);
            for (int i = 0; i < clusters; i++)
            {
                writer.TypeBegin("SkiResortMod.QuickRunsCluster");
                writer.PropertyName("label");
                writer.Write(QuickRunsToolSystem.ClusterKey(r.Clusters[i]));
                writer.PropertyName("runs");
                writer.Write(r.Clusters[i].Runs);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("batchRuns");
            writer.Write(t.BatchRuns);
            writer.PropertyName("notice");
            writer.Write(t.Notice ?? "");
            writer.PropertyName("trees");
            writer.Write(t.TreesOn);
            writer.PropertyName("treeLevel");
            writer.Write((int)t.TreeLevel);
            writer.PropertyName("treeLine");
            float line = t.TreeLine;
            writer.Write(float.IsInfinity(line) || float.IsNaN(line) ? -1 : (int)System.Math.Round(line));
            writer.PropertyName("groundMin");
            writer.Write((int)System.Math.Floor(SkiMath.Fin(t.GroundMin)));
            writer.PropertyName("groundMax");
            writer.Write((int)System.Math.Ceiling(SkiMath.Fin(t.GroundMax)));
            writer.PropertyName("group");
            writer.Write(t.TreeGroupIndex);
            writer.PropertyName("species");
            writer.Write(t.SpeciesPick);
            IReadOnlyList<QuickRunsToolSystem.SpeciesEntry> species = t.Species;
            writer.PropertyName("speciesNames");
            writer.ArrayBegin((uint)species.Count);
            for (int i = 0; i < species.Count; i++)
                writer.Write(species[i].Name ?? "");
            writer.ArrayEnd();
            writer.PropertyName("speciesGroups");
            writer.ArrayBegin((uint)species.Count);
            for (int i = 0; i < species.Count; i++)
                writer.Write((int)species[i].Group);
            writer.ArrayEnd();
            writer.PropertyName("plant");
            writer.Write(t.TreeToPlant);
            writer.PropertyName("remove");
            writer.Write(t.TreeRemove);
            writer.PropertyName("treesUndo");
            writer.Write(t.TreeBatchCount);
            writer.PropertyName("buildDone");
            writer.Write(t.BuildDone);
            writer.PropertyName("buildTotal");
            writer.Write(t.Building ? t.BuildTotal : 0);
            writer.PropertyName("planting");
            writer.Write(t.Planting);
            // Undo trees reuses the progress pair with planting false ("Removing trees N / M"). Same shape, contract unchanged.
            writer.PropertyName("treesDone");
            writer.Write(t.RemovingTrees ? t.RemoveDone : t.PlantDone);
            writer.PropertyName("treesTotal");
            writer.Write(t.Planting ? t.PlantTotal : t.RemovingTrees ? t.RemoveTotal : 0);
            // What Plant will cost: the ready preview's Temp cost per tree times the trees to plant. 0 without a preview
            writer.PropertyName("treesCost");
            writer.Write(t.TreeCost);
            // Why lines were dropped: the scan's reject histogram in QuickRunsRules.RejectBuckets buckets, only when the
            // scan has a result (a preview, or the refusal in the Region step). Zeros otherwise
            AutoPlanResult scan = t.Result;
            bool scanned = scan.Candidates > 0 && (preview || (t.Phase == QuickRunsToolSystem.ToolPhase.Region && t.StatusKey != null));
            writer.PropertyName("rejects");
            WriteInts(writer, QuickRunsRules.RejectCounts(scan.Rejects), scanned);
            // The site verdict: the whole percent and its tier (QuickRunsRules.SiteTier, 0 = unknown, no line)
            int sitePct = QuickRunsRules.SitePercent(t.SiteGrade);
            writer.PropertyName("sitePercent");
            writer.Write(sitePct);
            writer.PropertyName("siteTier");
            writer.Write((int)QuickRunsRules.SiteTierOf(sitePct));
            ResortPlan plan = t.Plan;   // Resort Planner v2
            QuickPodRow[] rows = plan != null ? t.PodRows : new QuickPodRow[0];
            writer.PropertyName("pods");
            writer.ArrayBegin((uint)rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                PlanPod pod = plan.Pods[i];
                QuickPodRow row = rows[i];
                writer.TypeBegin("SkiResortMod.QuickRunsPod");
                writer.PropertyName("id");
                writer.Write(pod.Id);
                writer.PropertyName("key");
                writer.Write(unchecked((int)pod.Key));
                writer.PropertyName("letter");
                writer.Write(QuickRunsPlanRules.Letter(pod.Id));
                writer.PropertyName("classKey");
                writer.Write(ClassKey(pod.PrimaryClass));
                writer.PropertyName("runs");
                writer.Write(shown.PodPistes[i]);
                writer.PropertyName("enabledRuns");
                writer.Write(shown.PodPistesOn[i]);
                writer.PropertyName("tracks");
                writer.Write(shown.PodTracksOn[i]);   // switched on, the meaning of the row's band counts
                writer.PropertyName("count");
                WriteInts(writer, shown.PodCount[i], true);
                writer.PropertyName("euGreen");
                writer.Write(shown.PodEuGreen[i]);
                writer.PropertyName("skiers");
                writer.Write((int)System.Math.Round(row.Skiers));
                writer.PropertyName("fee");
                writer.Write((int)System.Math.Min(row.Fee, int.MaxValue));
                writer.PropertyName("on");
                writer.Write(row.On);
                bool served = pod.Lift >= 0 && pod.Lift < plan.Lifts.Length;
                writer.PropertyName("liftId");
                writer.Write(served ? plan.Lifts[pod.Lift].Id : -1);
                writer.PropertyName("homeKey");
                writer.Write(served ? VerdictKey(plan.Lifts[pod.Lift].Home) : "");
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            int lifts = plan != null ? plan.Lifts.Length : 0;
            writer.PropertyName("planLifts");
            writer.ArrayBegin((uint)lifts);
            for (int i = 0; i < lifts; i++)
            {
                PlanLift lift = plan.Lifts[i];
                writer.TypeBegin("SkiResortMod.QuickRunsLift");
                writer.PropertyName("id");
                writer.Write(lift.Id);
                writer.PropertyName("key");
                writer.Write(unchecked((int)lift.Key));
                writer.PropertyName("origin");
                writer.Write((int)lift.Origin);
                writer.PropertyName("ordinal");
                writer.Write(QuickRunsPlanRules.Ordinal(plan, i));
                writer.PropertyName("typeKey");
                writer.Write(lift.TypeIndex < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[lift.TypeIndex].Id : "");
                writer.PropertyName("pod");
                writer.Write(lift.Pod);
                writer.PropertyName("lengthM");
                writer.Write(SkiMath.Fin(lift.LengthM));
                writer.PropertyName("riseM");
                writer.Write(SkiMath.Fin(lift.RiseM));
                writer.PropertyName("cost");
                writer.Write((int)System.Math.Min(System.Math.Max(lift.Cost, 0L), int.MaxValue));
                writer.PropertyName("serves");
                writer.Write(lift.Serves);
                writer.PropertyName("startsNearTop");
                writer.Write(lift.StartsNearTop);
                writer.PropertyName("homeKey");
                writer.Write(VerdictKey(lift.Home));
                writer.PropertyName("flagged");
                writer.Write(lift.BuildsFlagged);
                writer.PropertyName("waits");
                writer.Write(lift.HandFit && !lift.BuildsFlagged);
                writer.PropertyName("overLimitTowers");
                writer.Write(lift.OverLimitTowers);
                writer.PropertyName("on");
                writer.Write(t.IsLiftOn(i));   // the lift on AND its pod on
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            int proposed = 0, pinned = 0;
            for (int i = 0; i < lifts; i++)
                if (plan.Lifts[i].Origin == LiftOrigin.Pinned)
                    pinned++;
                else
                    proposed++;
            writer.PropertyName("plan");
            writer.TypeBegin("SkiResortMod.QuickRunsPlan");
            writer.PropertyName("liftsProposed");
            writer.Write(proposed);
            writer.PropertyName("liftsPinned");
            writer.Write(pinned);
            writer.PropertyName("runKm");
            writer.Write(plan != null ? SkiMath.Fin(plan.RunKm) : 0f);
            writer.PropertyName("trackKm");
            writer.Write(plan != null ? SkiMath.Fin(shown.TrackKm) : 0f);
            writer.PropertyName("runKmPerKm2");
            writer.Write(plan != null ? SkiMath.Fin(plan.RunKmPerKm2) : 0f);
            writer.PropertyName("deadEnds");
            writer.Write(plan != null ? plan.DeadEnds : 0);
            // The terrain's honest mix as whole percents: [Flat, green, blue, black and double black together, 0]. The three shown shares
            // come from QuickRunsPlanRules.MixPercents, the same numbers the tooltip prints (one rounded value each, the last = the rest)
            int mixG = 0, mixB = 0, mixK = 0;
            if (plan != null)
                QuickRunsPlanRules.MixPercents(plan.MountainMix, out mixG, out mixB, out mixK);
            writer.PropertyName("mountainMix");
            writer.ArrayBegin(5u);
            writer.Write(plan != null ? (int)System.Math.Round(SkiMath.Fin(plan.MountainMix[0]) * 100f) : 0);
            writer.Write(mixG);
            writer.Write(mixB);
            writer.Write(mixK);
            writer.Write(0);
            writer.ArrayEnd();
            // The site verdict's detail line (v1 keeps sitePercent / siteTier, Resort adds this one line). Content: pods whose lift meets its wanted
            // way home (field name kept from stage A), of the pods a lift serves, and the largest bench in hectares (one decimal)
            writer.PropertyName("sitePods");
            writer.Write(plan != null ? plan.Site.Pods : 0);
            writer.PropertyName("siteGreenHome");
            writer.Write(plan != null ? plan.Site.PodsWithGreenHome : 0);
            writer.PropertyName("siteBenchHa");
            writer.Write(plan != null ? (float)System.Math.Round(SkiMath.Fin(plan.Site.LargestBenchHa), 1) : 0f);
            writer.TypeEnd();
            // The plan sheet and the lift queue (the rows come from the sheet, not from the preview; same function as the state, rule R2)
            ResortLiftBuildSystem lb = LiftBuildSys();
            // the sheet of another area is written as the empty sheet (HubRules.PlanSheetShown), so the Lifts and Runs views of the
            // shown area do not list it
            bool sheetShown = PlanSheetShownNow(active, lb);
            ResortPlanSheet sheet = sheetShown ? lb?.Sheet : null;
            int n = sheet != null ? sheet.Count : 0;
            ResortPlan sheetPlan = t.Result?.Resort;   // the plan the rows came from, while the tool still holds it (FindPlanLift)
            writer.PropertyName("sheet");
            writer.TypeBegin("SkiResortMod.QuickRunsSheet");
            writer.PropertyName("rows");
            writer.ArrayBegin((uint)n);
            uint inFlight = lb != null ? lb.InFlightKey : 0u;
            IReadOnlyList<uint> pending = lb != null ? lb.PendingKeys : null;
            for (int i = 0; i < n; i++)
            {
                ResortPlanSheet.Row row = sheet.Rows[i];
                string step = row.Key == inFlight && lb.QueueRunning ? "building" : IsPending(pending, row.Key) ? "queued" : "";
                string group = ResortPlanSheet.ReasonGroup(row.ReasonKey);
                // How the line builds, from the plan of the same key (the sheet does not hold it): false for both when the plan is gone
                int planned = FindPlanLift(sheetPlan, row.Key);
                // Task 2c-l: a row not built yet that will wait or build flagged says why before the build, as the waiting row says it
                // after: the plan's reason key (PLAN_*, the queue's words) and its first over-limit tower
                bool before = row.State == SheetLiftState.Proposed && planned >= 0 && sheetPlan.Lifts[planned].HandFit;
                PlanLift pl = before ? sheetPlan.Lifts[planned] : default;
                if (before && group.Length == 0 && !pl.BuildsFlagged)
                    group = ResortPlanSheet.ReasonGroup(pl.PlanWhy);
                bool planOver = before && row.OverLimitTowers == 0 && pl.OverLimitTower > 0;
                writer.TypeBegin("SkiResortMod.QuickRunsSheetRow");
                writer.PropertyName("key");
                writer.Write(unchecked((int)row.Key));
                writer.PropertyName("name");
                writer.Write(row.Name ?? "");
                writer.PropertyName("typeKey");
                writer.Write(row.TypeIndex < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[row.TypeIndex].Id : "");
                writer.PropertyName("lengthM");
                writer.Write(SkiMath.Fin(Unity.Mathematics.math.distance(row.Bottom.xz, row.Top.xz)));
                writer.PropertyName("riseM");
                writer.Write(SkiMath.Fin(row.Top.y - row.Bottom.y));
                writer.PropertyName("cost");
                writer.Write((int)System.Math.Min(System.Math.Max(row.Cost, 0L), int.MaxValue));
                writer.PropertyName("on");
                writer.Write(row.On);
                writer.PropertyName("state");
                writer.Write(s_SheetStateNames[(int)row.State]);
                writer.PropertyName("step");
                writer.Write(step);
                writer.PropertyName("reasonKey");
                writer.Write(group.Length == 0 ? "" : LiftWhyPrefix + group + "]");
                writer.PropertyName("flagged");
                writer.Write(planned >= 0 && sheetPlan.Lifts[planned].BuildsFlagged);
                writer.PropertyName("waits");
                writer.Write(planned >= 0 && sheetPlan.Lifts[planned].HandFit && !sheetPlan.Lifts[planned].BuildsFlagged);
                // A built line with a tower over its sheave-train limit: the count, the first tower counted from the base,
                // its distance along the line, its bend and its train's limit. Zeros and -1 with none
                // A row not built yet carries the plan's tower (task 2c-l): the state tells the two apart
                writer.PropertyName("overLimitTowers");
                writer.Write(planOver ? pl.OverLimitTowers : row.OverLimitTowers);
                writer.PropertyName("overLimitTower");
                writer.Write(planOver ? pl.OverLimitTower : row.OverLimitTower);
                writer.PropertyName("overLimitAlongM");
                writer.Write(SkiMath.Fin(planOver ? pl.OverLimitAlongM : row.OverLimitAlongM));
                writer.PropertyName("overLimitBendDeg");
                writer.Write(SkiMath.Fin(planOver ? pl.OverLimitBendDeg : row.OverLimitBendDeg));
                writer.PropertyName("overLimitCapDeg");
                writer.Write(SkiMath.Fin(planOver ? pl.OverLimitCapDeg : row.OverLimitCapDeg));
                writer.PropertyName("need");
                writer.Write((int)row.Need);
                writer.PropertyName("station");
                UnityWriters.Write(writer, new Unity.Entities.Entity { Index = row.BaseStation.Index, Version = row.BaseStation.Version });
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            bool running = lb != null && lb.QueueRunning;
            writer.PropertyName("running");
            writer.Write(running);
            writer.PropertyName("index");
            writer.Write(lb != null ? lb.QueueIndex : 0);
            writer.PropertyName("total");
            writer.Write(running ? lb.QueueTotal : 0);
            writer.PropertyName("stopping");
            writer.Write(lb != null && lb.QueueStopping);
            // The lifts total (apart from the runs total): the lifts switched on and not built, the lifts not built, the built ones and the
            // estimate of the first group (stations plus line, SkiCatalog; stations a row already has are not taken off)
            writer.PropertyName("toBuild");
            writer.Write(sheet != null ? sheet.CountToBuild() : 0);
            writer.PropertyName("unbuilt");
            writer.Write(sheet != null ? sheet.CountUnbuilt() : 0);
            writer.PropertyName("built");
            writer.Write(sheet != null ? sheet.CountIn(SheetLiftState.Built) : 0);
            writer.PropertyName("cost");
            writer.Write(sheet != null ? (int)System.Math.Min(sheet.CostToBuild(), int.MaxValue) : 0);
            writer.PropertyName("notice");
            writer.Write(sheetShown ? lb?.Notice ?? "" : "");
            writer.TypeEnd();
            writer.TypeEnd();
        }

        /// <summary>The plan sheet shows on the hub's shown area (HubRules.PlanSheetShown): the sheet's area is the sign most of its
        /// lifts' base spots resolve to (the stats pass's sign index and tether, as a built lift's area). An empty sheet shows (nothing to hide).</summary>
        private bool PlanSheetShownNow(bool plannerActive, ResortLiftBuildSystem lb)
        {
            ResortPlanSheet sheet = lb?.Sheet;
            if (sheet == null || sheet.Count == 0 || m_Stats == null)
                return true;
            m_SheetSpots.Clear();
            for (int i = 0; i < sheet.Count; i++)
                m_SheetSpots.Add(sheet.Rows[i].Bottom.xz);
            EntityRef area = m_Stats.SignIndex.TryResolveMost(m_SheetSpots, SkiRunOwnershipSystem.TetherMeters, out EntityRef a) ? a : EntityRef.Null;
            EntityRef shownArea = new EntityRef(m_SelectedResort.Index, m_SelectedResort.Version);
            return HubRules.PlanSheetShown(plannerActive, lb.QueueRunning, area, shownArea);
        }

        private static readonly string[] s_SheetStateNames = System.Enum.GetNames(typeof(SheetLiftState));
        private const string LiftWhyPrefix = "SkiResort.Tooltip.QUICK_LIFT_WHY[";

        private static bool IsPending(IReadOnlyList<uint> pending, uint key)
        {
            if (pending == null)
                return false;
            for (int i = 0; i < pending.Count; i++)
                if (pending[i] == key)
                    return true;
            return false;
        }

        private static readonly string[] s_TerrainBandNames = System.Enum.GetNames(typeof(TerrainBand));
        private static readonly string[] s_VerdictNames = System.Enum.GetNames(typeof(HomeVerdict));

        private static string ClassKey(TerrainBand band) => QuickRunsRules.TipPrefix + "CLASS[" + s_TerrainBandNames[(int)band] + "]";

        /// <summary>"" without a verdict (None, or a pod without a lift). Else the verdict's tooltip locale key.</summary>
        private static string VerdictKey(HomeVerdict v) => v == HomeVerdict.None ? "" : QuickRunsRules.TipPrefix + "VERDICT[" + s_VerdictNames[(int)v] + "]";

        /// <summary>The index of the planned lift with this key, or -1 (no plan, or another plan).</summary>
        private static int FindPlanLift(ResortPlan plan, uint key)
        {
            if (plan == null)
                return -1;
            for (int i = 0; i < plan.Lifts.Length; i++)
                if (plan.Lifts[i].Key == key)
                    return i;
            return -1;
        }

        private static void WriteInts(IJsonWriter writer, int[] values, bool show)
        {
            writer.ArrayBegin((uint)values.Length);
            for (int i = 0; i < values.Length; i++)
                writer.Write(show ? values[i] : 0);
            writer.ArrayEnd();
        }

#if SKI_DEV
        /// <summary>The DUMP line (dev builds only, SKI_DEV).</summary>
        private void AppendQuickRunsDump(StringBuilder sb)
        {
            QuickRunsToolSystem t = m_QuickRunsTool;
            sb.Append("  quickRuns: option ").Append(QuickRunsToolSystem.OptionOn ? "on" : "off").Append(", armed ").Append(t.IsArmed)
              .Append(", disabled ").Append(t.IsDisabled).Append(", active ").Append(t.IsActive).Append(", phase ").Append(t.Phase)
              .Append(", corners ").Append(t.Corners).Append(", last scan '").Append(t.LastScanText).Append("', last build '")
              .Append(t.LastBuildText).Append("', batch ").Append(t.BatchRuns).Append(" run(s), trees ").Append(t.TreesOn ? "on" : "off")
              .Append(" (").Append(t.TreeBatchCount).Append(" undoable), hub revision ")
              .Append(t.HubRevision.ToString(CultureInfo.InvariantCulture)).Append('\n');
            ResortLiftBuildSystem lb = LiftBuildSys();
            if (lb != null)
                sb.Append("  planSheet: ").Append(lb.Sheet.Count).Append(" lift(s), revision ").Append(lb.Sheet.Revision.ToString(CultureInfo.InvariantCulture))
                  .Append(", queue ").Append(lb.QueueRunning ? $"running {lb.QueueIndex} / {lb.QueueTotal}{(lb.QueueStopping ? ", stopping" : "")}" : "idle")
                  .Append(", to build ").Append(lb.Sheet.CountToBuild()).Append(" (about ").Append(lb.Sheet.CostToBuild().ToString(CultureInfo.InvariantCulture))
                  .Append(")\n");
        }
#endif
    }
}
