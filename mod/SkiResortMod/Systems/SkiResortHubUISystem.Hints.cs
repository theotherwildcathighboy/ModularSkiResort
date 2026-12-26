// SkiResortHubUISystem, the hints of the Overview that the player hid.
//   `hiddenHints` (bindings.ts HiddenHintsArea): per ski area with a hidden hint the ids, until when and the count at the click. Panel binding,
//            no Demand: pushed while observed, when a click, the day or the area set moved.
// Triggers: hideHint (sign, id, count), showHint (sign, id). The entries are in the hidden setting HiddenHubHints (HiddenHintRules), not in the save: to lose
// one is harmless, and a save stays free of a type for it. One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_HintsBinding;
        private readonly List<HiddenHint> m_Hints = new List<HiddenHint>();
        private readonly List<HiddenHint> m_AsideRows = new List<HiddenHint>();
        private readonly List<Entity> m_HintSigns = new List<Entity>();
        private bool m_HintsWasActive;
        private string m_HintsText;   // the setting as sent: a new text (a hint hidden or brought back, a reset of all options) sends again
        private int m_HintsDay, m_HintsMonth, m_HintsResorts;

        private void OnHideHint(Entity sign, string id, int count) =>
            Trigger("hideHint", new Request { Kind = RequestKind.HideHint, Entity = sign, Text = id, Int = count, Bool = true });

        private void OnShowHint(Entity sign, string id) => Trigger("showHint", new Request { Kind = RequestKind.HideHint, Entity = sign, Text = id });

        private int NowMonthKey => SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate);

        /// <summary>The ski day, from 05:00 to 05:00.</summary>
        private int TodayKey => SkiDayRules.LearnDayKey(SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear), m_Time.normalizedTime * 24.0);

        private void ApplyHideHint(in Request r)
        {
            string what = $"{(r.Bool ? "hideHint" : "showHint")} {r.Text}";
            if (!IsSignRequest(r, what))
                return;
            var settings = Mod.Settings;
            if (settings == null || !HiddenHintRules.IsId(r.Text) || !HintPlace(r.Entity, out int x, out int z))
            {
                LastTriggerText = $"{what} -> refused";
                Mod.Log.Warn($"Hub: {what} refused (no settings, no such hint or a sign without a place){SourceSuffix(r.Source)}");
                return;
            }
            int now = NowMonthKey, today = TodayKey;
            int until = !r.Bool ? now : HiddenHintRules.ForToday(r.Text) ? -today : HiddenHintRules.NextOpening(now, OpeningMonth(r.Entity));
            HiddenHintRules.Parse(settings.HiddenHubHints, m_Hints);
            HiddenHintRules.Set(m_Hints, new HiddenHint { X = x, Z = z, Id = r.Text, Until = until, Count = r.Int }, now, today);
            settings.HiddenHubHints = HiddenHintRules.Format(m_Hints);
            settings.ApplyAndSave();
            LastTriggerText = $"{what} {SkiLog.Ent(r.Entity)}";
            Mod.Log.Info($"Hub: {what}, ski area {SkiLog.Ent(r.Entity)}{(r.Bool ? (until < 0 ? ", for today" : $", until month {until}") : "")}, {m_Hints.Count} hidden{SourceSuffix(r.Source)}");
        }

        /// <summary>The month (0..11) the area's ski season opens in, -1 = it runs all year or never.</summary>
        private int OpeningMonth(Entity sign)
        {
            SeasonWindow dates = m_Seasons.SavedOf(sign);
            int open = SeasonWindowRules.OpenMonth(dates), close = SeasonWindowRules.CloseMonth(dates);
            return open >= 0 && (close + 1) % SeasonWindowRules.Months == open ? -1 : open;
        }

        private bool HintPlace(Entity sign, out int x, out int z)
        {
            x = z = 0;
            if (!EntityManager.TryGetComponent(sign, out Game.Objects.Transform t))
                return false;
            x = (int)math.round(t.m_Position.x);
            z = (int)math.round(t.m_Position.z);
            return true;
        }

        private void PushHints()
        {
            bool active = m_HintsBinding.active;
            if (active)
            {
                int day = TodayKey, month = NowMonthKey, resorts = m_Stats.ResortsRevision;
                string text = Mod.Settings?.HiddenHubHints;
                if (!m_HintsWasActive || !ReferenceEquals(text, m_HintsText) || day != m_HintsDay || month != m_HintsMonth || resorts != m_HintsResorts)
                {
                    m_HintsText = text;
                    m_HintsDay = day;
                    m_HintsMonth = month;
                    m_HintsResorts = resorts;
                    m_HintsBinding.Update();
                }
            }
            m_HintsWasActive = active;
        }

        private void WriteHiddenHints(IJsonWriter writer)
        {
            HiddenHintRules.Parse(Mod.Settings?.HiddenHubHints, m_Hints);
            int now = NowMonthKey, today = TodayKey;
            m_HintSigns.Clear();
            for (int i = 0; m_Hints.Count > 0 && i < m_Stats.ResortCount; i++)
            {
                Entity sign = m_Stats.GetResort(i).Sign;
                if (sign != Entity.Null && CollectHints(sign, now, today) > 0)
                    m_HintSigns.Add(sign);
            }
            writer.ArrayBegin((uint)m_HintSigns.Count);
            foreach (Entity sign in m_HintSigns)
            {
                CollectHints(sign, now, today);
                writer.TypeBegin("SkiResortMod.HiddenHintsArea");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, sign);
                writer.PropertyName("ids");
                writer.ArrayBegin((uint)m_AsideRows.Count);
                foreach (HiddenHint h in m_AsideRows)
                    writer.Write(h.Id);
                writer.ArrayEnd();
                writer.PropertyName("until");
                writer.ArrayBegin((uint)m_AsideRows.Count);
                foreach (HiddenHint h in m_AsideRows)
                    writer.Write(h.Until < 0 ? -1 : h.Until);
                writer.ArrayEnd();
                writer.PropertyName("counts");
                writer.ArrayBegin((uint)m_AsideRows.Count);
                foreach (HiddenHint h in m_AsideRows)
                    writer.Write(h.Count);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        private int CollectHints(Entity sign, int nowKey, int today)
        {
            m_AsideRows.Clear();
            if (HintPlace(sign, out int x, out int z))
                foreach (HiddenHint h in m_Hints)
                    if (h.X == x && h.Z == z && HiddenHintRules.Holds(h, nowKey, today))
                        m_AsideRows.Add(h);
            return m_AsideRows.Count;
        }
    }
}
