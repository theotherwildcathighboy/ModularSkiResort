// The hints of the Overview that the player hid (HiddenHintRules): HH-1 the text of the setting, HH-2 hide and bring back, HH-3 until when.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class HiddenHintTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            var hints = new List<HiddenHint>();
            HiddenHintRules.Parse("-120,45,groom,24340;5,6,p15,24341;5,6,P15,24341;5,6,x;a,6,p1,2;5,6,p1,;;5,6,abcdefghijklmnopq,9", hints);
            string text = HiddenHintRules.Format(hints);
            check(text == "-120,45,groom,24340;5,6,p15,24341", "HH-1a whole entries survive, broken ones are left out", text);
            HiddenHintRules.Parse(null, hints);
            check(hints.Count == 0 && HiddenHintRules.Format(hints) == "", "HH-1b no setting is no entry", hints.Count.ToString());
            check(HiddenHintRules.IsId("p12n1x2y3z4") && !HiddenHintRules.IsId("") && !HiddenHintRules.IsId("a;b") && !HiddenHintRules.IsId("a,b") && !HiddenHintRules.IsId(null),
                "HH-1c an id cannot break the text", "");

            HiddenHintRules.Set(hints, 1, 2, "groom", 110, 100);
            HiddenHintRules.Set(hints, 1, 2, "groom", 112, 100);
            HiddenHintRules.Set(hints, 9, 2, "groom", 105, 100);
            check(hints.Count == 2 && Hidden(hints, 1, 2, "groom", 111) && !Hidden(hints, 1, 2, "groom", 112) && !Hidden(hints, 1, 3, "groom", 101),
                "HH-2a one entry per hint and area, over from its month on", HiddenHintRules.Format(hints));
            HiddenHintRules.Set(hints, 1, 2, "groom", 106, 106);
            check(hints.Count == 0, "HH-2b bring back removes it, and an entry that is over leaves too", HiddenHintRules.Format(hints));
            for (int i = 0; i < HiddenHintRules.MaxEntries + 3; i++)
                HiddenHintRules.Set(hints, i, 0, "p1", 200, 100);
            check(hints.Count == HiddenHintRules.MaxEntries && hints[0].X == 3, "HH-2c the oldest entries leave first", $"{hints.Count}, first {hints[0].X}");

            const int january = 2027 * 12;   // month 0
            check(HiddenHintRules.NextOpening(january, 10) == january + 10, "HH-3a in January: until November", "");
            check(HiddenHintRules.NextOpening(january + 10, 10) == january + 22, "HH-3b in the month it opens: until next year's", "");
            check(HiddenHintRules.NextOpening(january + 11, 10) == january + 22, "HH-3c in December: until next November", "");
            check(HiddenHintRules.NextOpening(january, -1) == january + 12, "HH-3d open all year: a year", "");
        }

        private static bool Hidden(List<HiddenHint> hints, int x, int z, string id, int now)
        {
            foreach (HiddenHint h in hints)
                if (h.Id == id && HiddenHintRules.Hides(h, x, z, now))
                    return true;
            return false;
        }
    }
}
