// SkiResortHubUISystem, the old-run conversion card (contracts 66 to 68, 1.1 PLAN-1.1 T5; DECISIONS 712 Q4 (a), critique W6). TrailConvertSystem
// decides everything; this file shows it and passes the player's choice on.
// Binding `convert` (bindings.ts ConvertState, one shape, every field every time): phase (TrailConvertSystem.Phase), open (the card is
// shown in place of the panel body; closed, a one-line notice stays), runs, done / total (Preparing), the plan totals, backupFailed,
// backupName, undone (contract 67: the last choice was Undo conversion: the card says the old runs stay out of service), trailsLost (trails a load by
// an older version took away: a notice line with a Dismiss button, 0 = none), refused (contract 68: the bulldozer was refused on an old
// run in the last seconds; the hub opens at most once per TrailConvertRules.RefusalOpenGapS and shows a short notice), rows (at most AttentionMax runs that need the player's eye)
// and more (the rest).
// Keep trails and Undo conversion are flags here (UIUpdate); TrailConvertSystem applies them in PostTool (gate UIPHASEDEL).
// Triggers: convertCard (open; false also dismisses the trails-lost notice), convertRun (Convert, or Convert without a backup after a failed one), convertKeep, convertUndo.
// The hub opens itself once at a load that found old runs or converted ones waiting (W6: the choice is forced into view). Closing the hub
// closes the card (the map preview goes with it); the notice line reopens it.

using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int AttentionMax = 4;

        private TrailConvertSystem m_ConvertSystem;
        private RawValueBinding m_ConvertBinding;
        private int m_ConvertSeen = int.MinValue;
        private bool m_ConvertWasActive;
        private readonly List<TrailConvertSystem.AttentionRow> m_ConvertRows = new List<TrailConvertSystem.AttentionRow>();

        private TrailConvertSystem ConvertSystem => m_ConvertSystem ?? (m_ConvertSystem = World.GetOrCreateSystemManaged<TrailConvertSystem>());

        private void OnConvertCard(bool open) => Trigger("convertCard", new Request { Kind = RequestKind.ConvertCard, Bool = open });

        private void OnConvertRun() => Trigger("convertRun", new Request { Kind = RequestKind.ConvertRun });

        private void OnConvertKeep() => Trigger("convertKeep", new Request { Kind = RequestKind.ConvertKeep });

        private void OnConvertUndo() => Trigger("convertUndo", new Request { Kind = RequestKind.ConvertUndo });

        private void ApplyConvert(Request r)
        {
            TrailConvertSystem c = ConvertSystem;
            string source = "hub" + SourceSuffix(r.Source);
            switch (r.Kind)
            {
                case RequestKind.ConvertCard:
                    c.SetCard(r.Bool, source);
                    LastTriggerText = $"convertCard {(r.Bool ? "open" : "closed")}";
                    break;
                case RequestKind.ConvertRun:
                    c.RequestConvert(source);
                    LastTriggerText = "convertRun";
                    break;
                case RequestKind.ConvertKeep:
                    c.RequestKeep(source);
                    LastTriggerText = "convertKeep";
                    break;
                case RequestKind.ConvertUndo:
                    c.RequestUndo(source);
                    LastTriggerText = "convertUndo";
                    break;
            }
        }

        /// <summary>The card closes with the hub (the map preview goes with it).</summary>
        private void CloseConvertCardWithHub()
        {
            if (m_ConvertSystem != null && m_ConvertSystem.CardOpen)
                m_ConvertSystem.SetCard(false, "hub closed");
        }

        /// <summary>`convert`: pushes when the conversion moved or the binding was just subscribed; opens the hub once at a load with work.</summary>
        private void PushConvert()
        {
            TrailConvertSystem c = ConvertSystem;
            if (c.TakeOpenHubRequest())
                SetOpen(true, "old runs wait for the conversion choice, trails were lost, or the bulldozer was refused on an old run");
            bool active = m_ConvertBinding.active;
            if (!active)
            {
                m_ConvertWasActive = false;
                return;
            }
            int rev = c.Revision;
            if (m_ConvertWasActive && rev == m_ConvertSeen)
                return;
            m_ConvertWasActive = true;
            m_ConvertSeen = rev;
            m_ConvertBinding.Update();
        }

        /// <summary>bindings.ts ConvertState (one shape: every field, every time).</summary>
        private void WriteConvert(IJsonWriter writer)
        {
            TrailConvertSystem c = ConvertSystem;
            c.Totals(out int corridors, out int networks, out int bowls, out int lost, out int trails, out int refund, out int bandsKept,
                out int featuresDropped);
            c.Attention(m_ConvertRows, AttentionMax, out int more);
            writer.TypeBegin("SkiResortMod.ConvertState");
            writer.PropertyName("phase");
            writer.Write((int)c.CurrentPhase);
            writer.PropertyName("open");
            writer.Write(c.CardOpen);
            writer.PropertyName("runs");
            writer.Write(c.RunCount);
            writer.PropertyName("done");
            writer.Write(c.PrepDone);
            writer.PropertyName("total");
            writer.Write(c.PrepTotal);
            writer.PropertyName("corridors");
            writer.Write(corridors);
            writer.PropertyName("networks");
            writer.Write(networks);
            writer.PropertyName("bowls");
            writer.Write(bowls);
            writer.PropertyName("lost");
            writer.Write(lost);
            writer.PropertyName("trails");
            writer.Write(trails);
            writer.PropertyName("refund");
            writer.Write(refund);
            writer.PropertyName("bandsKept");
            writer.Write(bandsKept);
            writer.PropertyName("featuresDropped");
            writer.Write(featuresDropped);
            writer.PropertyName("backupFailed");
            writer.Write(c.BackupFailed);
            writer.PropertyName("backupName");
            writer.Write(c.BackupName ?? "");
            writer.PropertyName("undone");
            writer.Write(c.Undone);
            writer.PropertyName("trailsLost");
            writer.Write(c.TrailsLost);
            writer.PropertyName("refused");
            writer.Write(c.RefusalNotice);
            writer.PropertyName("rows");
            writer.ArrayBegin(m_ConvertRows.Count);
            foreach (TrailConvertSystem.AttentionRow row in m_ConvertRows)
            {
                writer.TypeBegin("SkiResortMod.ConvertRow");
                writer.PropertyName("name");
                writer.Write(row.Name ?? "");
                writer.PropertyName("what");
                writer.Write((int)row.What);
                writer.PropertyName("refund");
                writer.Write(row.Refund);
                writer.PropertyName("band");
                writer.Write((int)row.Band);
                writer.PropertyName("shapeBand");
                writer.Write((int)row.ShapeBand);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("more");
            writer.Write(more);
            writer.TypeEnd();
        }
    }
}
