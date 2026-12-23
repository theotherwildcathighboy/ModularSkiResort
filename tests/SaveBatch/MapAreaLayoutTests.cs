// SL-MA: the player's changes to the trail map, its areas (two buffers) and its art style (a component), all on the Welcome Sign. See the Program.cs header.
//   SL-MA1 both rows are v1 (MapArea 81 bytes, MapLift 37 bytes), buffers, appended after LiftNumber; no dated release names them before 1.2.0.
//   SL-MA2 rows with every field nonzero survive save + reload, the version byte first; the self-aliases are the stripped saved AQNs.
//   SL-MA3 the spare rule: MapAreaRows.Write keeps the spare fields and the unknown flag bits of a row that was there.
//   SL-MA4 edits made in one session come back in the next: names (64 bytes, cut at a whole character), views, picture off, a moved lift.
//   SL-MA5 a save without the buffers has no edits, and damaged rows are left out without an error.
//   SL-MA6 a lift that was gone at save time loads as Entity.Null: its row waits, and the lift built again in its place takes its area.
//   SL-MA7 the art style is a v1 component of 9 bytes after NoticesClosed; the style and the spare survive save + reload and a change of style.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;
using Unity.Mathematics;

namespace SaveBatch
{
    public static class MapAreaLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            SaveLayouts.Layout area = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiMapArea"), lift = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiMapLift");
            if (!check(area != null && lift != null, "SL-MA1", "a trail map area row is missing from SaveLayouts.All"))
                return;
            int after = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiLiftNumber"), at = Array.IndexOf(SaveLayouts.All, area);
            check(area.Kind == SaveLayouts.KindBuffer && area.Versions.Length == 1 && area.Current.Bytes == 81 && at > after, "SL-MA1", "MapArea is one buffer layout of 81 bytes after LiftNumber");
            check(lift.Kind == SaveLayouts.KindBuffer && lift.Versions.Length == 1 && lift.Current.Bytes == 37 && Array.IndexOf(SaveLayouts.All, lift) == at + 1, "SL-MA1", "MapLift is one buffer layout of 37 bytes after MapArea");
            string path = Path.Combine(root, "release", "CHANGELOG.md");
            bool dated = false;
            foreach (string l in File.Exists(path) ? File.ReadAllLines(path) : new string[0])
                if (l.StartsWith("## "))
                    dated = LayoutTests.DatedBefore(l, "1.2.0");
                else if (dated && l.Contains("Layout versions:"))
                    check(!l.Contains("MapArea") && !l.Contains("MapLift"), "SL-MA1", "a dated release before 1.2.0 names the trail map area rows");
            check(LayoutTests.Dated(root, "1.2.0") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiMap")), "SL-MA1", "a trail map area row is in LayoutTests.Shipped before 1.2.0 is dated");

            var a = new SkiMapArea { m_Id = 3, m_Flags = unchecked((int)0x80000003), m_View = 17, m_N0 = 0x1122334455667788, m_N1 = 2, m_N2 = 3, m_N3 = 4, m_N4 = 5, m_N5 = 6, m_N6 = 7,
                m_N7 = unchecked((long)0xFEDCBA9876543210), m_Spare = 0x5A5A1234, m_Version = SkiMapArea.CurrentVersion };
            var b = new SkiMapLift { m_Lift = new Entity { Index = 4242, Version = 1 }, m_BaseArea = 1, m_TopArea = 3, m_BaseX = -123456, m_BaseZ = 654321, m_TopX = 7, m_TopZ = -8, m_Flags = 0x40000001,
                m_Spare = 0x1234, m_Version = SkiMapLift.CurrentVersion };
            check(Reload(a, out int na, out byte va).Equals(a) && na == 81 && va == 1, "SL-MA2", "SkiMapArea wrote " + na + " bytes or a field did not come back");
            check(Reload(b, out int nb, out byte vb).Equals(b) && nb == 37 && vb == 1, "SL-MA2", "SkiMapLift wrote " + nb + " bytes or a field did not come back");
            foreach (Type t in new[] { typeof(SkiMapArea), typeof(SkiMapLift) })
            {
                object[] alias = t.GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
                check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems." + t.Name + ", SkiResortMod", "SL-MA2", t.Name + ": the self-alias is missing or not the stripped saved AQN");
            }

            // two areas, two lifts in each, as the split gives them
            var now = new List<PanoramaAreaEdits.LiftNow> { Lift(11, 0f, 0), Lift(12, 300f, 0), Lift(13, 4000f, 1), Lift(14, 4300f, 1) };
            var none = new List<PanoramaAreaEdits.TrailNow>();
            var e = new PanoramaAreaEdits();
            string longName = string.Concat(Enumerable.Repeat("\u96ea\u5c71", 20));
            e.Rename(now, 2, 1, longName);
            e.Rename(now, 2, 2, "Osterhang f\u00fcr Kinder");
            e.Turn(now, 2, 2, 23, 1);
            e.SetPicture(now, 2, 1, false);
            e.Move(now, 2, now[1].Key, 2);
            var areas = new List<SkiMapArea>();
            var lifts = new List<SkiMapLift>();
            MapAreaRows.Write(e, areas, lifts, areas, lifts);
            check(areas.Count == 2 && lifts.Count == 4, "SL-MA4", $"the edits wrote {areas.Count} areas and {lifts.Count} lifts, want 2 and 4");
            PanoramaAreaEdits r = Reload(areas, lifts, null);
            check(r.Areas[0].Name == PanoramaAreaEdits.Fit(longName) && System.Text.Encoding.UTF8.GetByteCount(r.Areas[0].Name) == 63, "SL-MA4", "a long name did not come back cut at a whole character");
            check(r.Areas[1].Name == "Osterhang f\u00fcr Kinder" && r.Areas[1].View == 0 && r.Areas[0].View == -1 && r.Areas[0].PictureOff && !r.Areas[1].PictureOff, "SL-MA4", "a name, a view or picture off did not come back");
            PanoramaAreaEdits.Resolved shown = r.Resolve(now, none, 2);
            check(shown.LiftBase.SequenceEqual(new[] { 0, 1, 1, 1 }) && shown.LiftTop.SequenceEqual(new[] { 0, 1, 1, 1 }), "SL-MA4", "the moved lift did not come back in its new area");

            // the spare fields of rows that are there
            for (int i = 0; i < areas.Count; i++)
            {
                SkiMapArea x = areas[i];
                x.m_Spare = 77 + i;
                x.m_Flags |= 0x40000000;
                areas[i] = x;
            }
            for (int i = 0; i < lifts.Count; i++)
            {
                SkiMapLift x = lifts[i];
                x.m_Spare = 99 + i;
                x.m_Flags |= 0x20000000;
                lifts[i] = x;
            }
            r = Reload(areas, lifts, null);
            r.Rename(now, 2, 1, "");
            var areas2 = new List<SkiMapArea>();
            var lifts2 = new List<SkiMapLift>();
            MapAreaRows.Write(r, areas, lifts, areas2, lifts2);
            check(areas2.Select((x, i) => x.m_Spare == 77 + i && (x.m_Flags & 0x40000000) != 0).All(x => x) && lifts2.Select((x, i) => x.m_Spare == 99 + i && (x.m_Flags & 0x20000000) != 0).All(x => x),
                "SL-MA3", "writing the rows again lost a spare field or an unknown flag bit");
            check(areas2[0].Name == null && areas2[0].m_N0 == 0 && areas2[0].m_N7 == 0, "SL-MA3", "an emptied name left bytes behind");

            check(!MapAreaRows.Read(new SkiMapArea[0], new SkiMapLift[0]).Any, "SL-MA5", "a save without the buffers has edits");
            var broken = MapAreaRows.Read(new[] { new SkiMapArea { m_Id = 0 }, new SkiMapArea { m_Id = 4, m_Flags = 2, m_View = 900, m_N0 = -1 }, new SkiMapArea { m_Id = 4 } },
                new[] { new SkiMapLift { m_BaseArea = 4, m_TopArea = 9 }, new SkiMapLift { m_BaseArea = 4, m_TopArea = 4 } });
            check(broken.Areas.Count == 1 && broken.Lifts.Count == 1 && broken.Areas[0].View == PanoramaAreaEdits.Views - 1, "SL-MA5", "damaged rows were not left out or put in range");
            broken.Resolve(now, none, 2);
            check(broken.Lifts.Count(x => !x.Gone) == now.Count, "SL-MA5", "the lifts of a damaged save did not join its area");

            // the moved lift was deleted before the save, then built again 40 m away
            r = Reload(areas, lifts, now[1].Key);
            check(r.Lifts[1].Lift == 0 && r.Lifts[1].Gone, "SL-MA6", "the row of a lift that was gone at save time is not waiting");
            var less = now.Where((x, i) => i != 1).ToList();
            shown = r.Resolve(less, none, 2);
            check(shown.LiftBase.SequenceEqual(new[] { 0, 1, 1 }) && r.Lifts.Count(x => x.Gone) == 1, "SL-MA6", "a deleted lift changed another lift's area");
            MapAreaRows.Write(r, areas, lifts, areas2, lifts2);
            check(lifts2.Count(x => (x.m_Flags & SkiMapLift.FlagGone) != 0 && x.m_Lift.Equals(Entity.Null)) == 1, "SL-MA6", "the waiting row was not saved again");
            r = Reload(areas2, lifts2, null);
            var again = new List<PanoramaAreaEdits.LiftNow>(less) { Lift(55, 340f, 0) };
            shown = r.Resolve(again, none, 2);
            check(shown.LiftBase[3] == 1 && r.Lifts.All(x => !x.Gone), "SL-MA6", "the lift built again in the same place did not take its old area");

            SaveLayouts.Layout look = SaveLayouts.All.FirstOrDefault(x => x.TypeName == "SkiMapStyle");
            check(look != null && look.Kind == SaveLayouts.KindComponent && look.Versions.Length == 1 && look.Current.Bytes == 9 && look.Current.Appended == "m_Style:i32 m_Spare:i32" &&
                  Array.IndexOf(SaveLayouts.All, look) > Array.FindIndex(SaveLayouts.All, x => x.TypeName == "SkiNoticesClosed"), "SL-MA7", "MapStyle is one component layout of 9 bytes after NoticesClosed");
            foreach (int style in new[] { 0, 1, 2, 77, -1 })
                foreach (int spare in new[] { 0, 99, int.MinValue })
                {
                    SkiMapStyle back = Reload(new SkiMapStyle(style) { m_Spare = spare }, out int ns, out byte vs), other = back.WithStyle(2);
                    check(ns == 9 && vs == SkiMapStyle.CurrentVersion && back.m_Style == style && back.m_Spare == spare && other.m_Style == 2 && other.m_Spare == spare, "SL-MA7",
                        "style " + style + " with spare " + spare + " did not come back");
                }
            check(((FormerlySerializedAsAttribute)typeof(SkiMapStyle).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false).Single()).oldName == "SkiResortMod.Systems.SkiMapStyle, SkiResortMod",
                "SL-MA7", "SkiMapStyle: the self-alias is not the stripped saved AQN");
            Program.Info("SL-MA MapArea v1 = 81 B, MapLift v1 = 37 B, MapStyle v1 = 9 B; edits, spare fields and waiting rows kept across reload");
        }

        private static PanoramaAreaEdits.LiftNow Lift(int index, float x, int part) => new PanoramaAreaEdits.LiftNow { Key = MapAreaRows.KeyOf(new Entity { Index = index, Version = 1 }), Base = new float2(x, 0f), Top = new float2(x, 900f), AutoBase = part, AutoTop = part };

        /// <summary>The edits after a save and a load. <paramref name="gone"/>: a lift that was deleted before the save (its entity is written as -1).</summary>
        private static PanoramaAreaEdits Reload(List<SkiMapArea> areas, List<SkiMapLift> lifts, long? gone) =>
            MapAreaRows.Read(areas.Select(a => Reload(a, out _, out _)).ToList(), lifts.Select(l =>
            {
                if (l.m_Lift.Equals(Entity.Null) || gone.HasValue && MapAreaRows.KeyOf(l.m_Lift) == gone.Value)
                    l.m_Lift = new Entity { Index = -1 };
                return Reload(l, out _, out _);
            }).ToList());

        private static T Reload<T>(T v, out int bytes, out byte first) where T : struct, ISerializable
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            first = w.Bytes[0];
            var back = new T();
            var r = new ByteReader(w.Bytes);
            back.Deserialize(r);
            return back;
        }
    }
}
