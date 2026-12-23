// PanoramaAreaEdits.cs - the player's changes to the areas of the trail map, and how they live on while lifts and trails come and go. Pure
// (System and Unity.Mathematics only); MapAreaRows (SkiMapArea.cs) saves it.
// Without an edit the areas are PanoramaParts' split. The first edit writes down which area each lift belongs to (both ends: a lift can link
// two areas); from then on that list decides, so a new trail cannot reshuffle areas the player has named. Trails are never written down: a
// trail goes with the nearest lift of its automatic part. Resolve brings the list up to date and gives the areas to draw.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The edits of one ski area.</summary>
    public sealed class PanoramaAreaEdits
    {
        /// <summary>One lift: its key (the bottom station), where its stations stood, the areas of its two ends. Gone: the lift no longer exists;
        /// the row waits for a lift built in the same place.</summary>
        public struct LiftRow
        {
            public long Lift;
            public float2 Base, Top;
            public int BaseArea, TopArea;
            public bool Gone;
        }

        /// <summary>One area: Name null = the automatic name; View -1 = the automatic view, else a step of Views.</summary>
        public sealed class AreaRow
        {
            public int Id;
            public string Name;
            public bool PictureOff;
            public int View = -1;
        }

        public struct LiftNow
        {
            public long Key;
            public float2 Base, Top;
            public int AutoBase, AutoTop;
        }

        public struct TrailNow
        {
            public float2 Top, Bottom;
            public int Auto;
        }

        /// <summary>The areas as they stand. LiftBase, LiftTop and Trail index Areas. Lifts: ends per area, 0 = an empty area (no picture, still a
        /// place to move a lift to).</summary>
        public sealed class Resolved
        {
            public readonly List<AreaRow> Areas = new List<AreaRow>();
            public int[] LiftBase, LiftTop, Trail, Ends;

            public bool Pictured(int area) => Ends[area] > 0 && !Areas[area].PictureOff;
        }

        /// <summary>A new lift with both stations this close to those of a removed one is that lift, rebuilt.</summary>
        public const float RebuiltM = 60f;

        /// <summary>Rows of removed lifts kept, the newest ones.</summary>
        public const int MaxGone = 32;

        /// <summary>A name's length in UTF-8 bytes (the saved field's size).</summary>
        public const int NameBytes = 64;

        /// <summary>At most this many areas with a lift, and the directions a view may look (15 degree steps).</summary>
        public const int MaxParts = 4, Views = 24;

        public readonly List<LiftRow> Lifts = new List<LiftRow>();
        public readonly List<AreaRow> Areas = new List<AreaRow>();

        /// <summary>The art style of the ski area's map (PanoramaStyle). It has nothing to do with the areas: Any and Reset leave it out.</summary>
        public int Style;

        public bool Any => Areas.Count > 0;

        // ---- what the player does (area: its Id; false when the area or the lift is not there) ---------------------------------------------

        /// <summary>An empty text gives the automatic name back.</summary>
        public bool Rename(IReadOnlyList<LiftNow> lifts, int parts, int area, string text)
        {
            Begin(lifts, parts);
            AreaRow row = Areas.Find(a => a.Id == area);
            if (row == null)
                return false;
            text = Fit((text ?? "").Trim());
            row.Name = text.Length == 0 ? null : text;
            return true;
        }

        public bool SetPicture(IReadOnlyList<LiftNow> lifts, int parts, int area, bool on)
        {
            Begin(lifts, parts);
            AreaRow row = Areas.Find(a => a.Id == area);
            if (row == null)
                return false;
            row.PictureOff = !on;
            return true;
        }

        /// <summary>Turns an area's view one step (<paramref name="steps"/> 1 = right, -1 = left) from the view it shows now. The view then stays
        /// where the player put it, whatever is built.</summary>
        public bool Turn(IReadOnlyList<LiftNow> lifts, int parts, int area, int viewNow, int steps)
        {
            Begin(lifts, parts);
            AreaRow row = Areas.Find(a => a.Id == area);
            if (row == null)
                return false;
            row.View = ((viewNow + steps) % Views + Views) % Views;
            return true;
        }

        /// <summary>Moves a lift with both ends to an area; its trails follow.</summary>
        public bool Move(IReadOnlyList<LiftNow> lifts, int parts, long lift, int area)
        {
            Begin(lifts, parts);
            int at = Lifts.FindIndex(r => r.Lift == lift && !r.Gone);
            if (at < 0 || !Areas.Exists(a => a.Id == area))
                return false;
            LiftRow row = Lifts[at];
            row.BaseArea = row.TopArea = area;
            Lifts[at] = row;
            return true;
        }

        public void Reset()
        {
            Lifts.Clear();
            Areas.Clear();
        }

        /// <summary>Cuts a name to NameBytes without splitting a character.</summary>
        public static string Fit(string text)
        {
            int n = text.Length;
            while (n > 0 && (System.Text.Encoding.UTF8.GetByteCount(text.Substring(0, n)) > NameBytes || char.IsHighSurrogate(text[n - 1])))
                n--;
            return text.Substring(0, n);
        }

        // ---- the list and the ground --------------------------------------------------------------------------------------------------------

        private void Begin(IReadOnlyList<LiftNow> lifts, int parts)
        {
            if (Any)
            {
                Update(lifts, parts);
                return;
            }
            for (int p = 0; p < parts; p++)
                Areas.Add(new AreaRow { Id = p + 1 });
            foreach (LiftNow l in lifts)
                Lifts.Add(new LiftRow { Lift = l.Key, Base = l.Base, Top = l.Top, BaseArea = l.AutoBase + 1, TopArea = l.AutoTop + 1 });
        }

        /// <summary>Brings the rows up to date with the lifts there are: removed lifts are marked, a rebuilt lift takes its old row, a new lift
        /// joins (Join). An unnamed area that no lift stands in or waits for then goes.</summary>
        private void Update(IReadOnlyList<LiftNow> lifts, int parts)
        {
            var now = new Dictionary<long, int>();
            for (int i = 0; i < lifts.Count; i++)
                now[lifts[i].Key] = i;
            bool changed = false;
            for (int r = 0; r < Lifts.Count; r++)
            {
                LiftRow row = Lifts[r];
                bool was = row.Gone;
                row.Gone = !now.TryGetValue(row.Lift, out int i);
                changed |= was != row.Gone;
                if (!row.Gone)
                {
                    row.Base = lifts[i].Base;
                    row.Top = lifts[i].Top;
                    now.Remove(row.Lift);
                }
                Lifts[r] = row;
            }
            var fresh = new List<int>(now.Values);
            fresh.Sort();
            changed |= fresh.Count > 0;
            for (int k = fresh.Count - 1; k >= 0; k--)
            {
                LiftNow l = lifts[fresh[k]];
                int best = -1;
                float near = 2f * RebuiltM;
                for (int r = 0; r < Lifts.Count; r++)
                {
                    float a = math.distance(Lifts[r].Base, l.Base), b = math.distance(Lifts[r].Top, l.Top);
                    if (Lifts[r].Gone && a <= RebuiltM && b <= RebuiltM && a + b < near)
                    {
                        near = a + b;
                        best = r;
                    }
                }
                if (best < 0)
                    continue;
                LiftRow row = Lifts[best];
                Lifts[best] = new LiftRow { Lift = l.Key, Base = l.Base, Top = l.Top, BaseArea = row.BaseArea, TopArea = row.TopArea };
                fresh.RemoveAt(k);
            }
            Join(lifts, parts, fresh);
            int gone = 0;
            for (int r = Lifts.Count - 1; r >= 0; r--)
                if (Lifts[r].Gone && ++gone > MaxGone)
                    Lifts.RemoveAt(r);
            for (int a = Areas.Count - 1; changed && a >= 0 && Areas.Count > 1; a--)
            {
                int id = Areas[a].Id;
                if (Areas[a].Name == null && !Lifts.Exists(r => r.BaseArea == id || r.TopArea == id))
                    Areas.RemoveAt(a);
            }
        }

        /// <summary>A new lift: where the automatic split finds a part that holds new lifts only, that part is a new area (while there are fewer than
        /// MaxParts with a lift). Every other end joins the area of the nearest station.</summary>
        private void Join(IReadOnlyList<LiftNow> lifts, int parts, List<int> fresh)
        {
            if (fresh.Count == 0)
                return;
            var old = new bool[math.max(1, parts)];
            for (int i = 0; i < lifts.Count; i++)
                if (!fresh.Contains(i))
                    old[lifts[i].AutoBase] = old[lifts[i].AutoTop] = true;
            var live = new HashSet<int>();
            foreach (LiftRow r in Lifts)
                if (!r.Gone)
                {
                    live.Add(r.BaseArea);
                    live.Add(r.TopArea);
                }
            var made = new int[old.Length];
            int next = 1, known = Lifts.Count;
            foreach (AreaRow a in Areas)
                next = math.max(next, a.Id + 1);
            foreach (int i in fresh)
            {
                int End(int part, float2 at)
                {
                    if (!old[part] && made[part] == 0 && live.Count < MaxParts)
                    {
                        made[part] = next++;
                        live.Add(made[part]);
                        Areas.Add(new AreaRow { Id = made[part] });
                    }
                    if (!old[part] && made[part] != 0)
                        return made[part];
                    int area = Areas[0].Id;
                    float near = float.MaxValue;
                    for (int r = 0; r < known; r++)
                    {
                        if (Lifts[r].Gone)
                            continue;
                        float b = math.distance(Lifts[r].Base, at), t = math.distance(Lifts[r].Top, at);
                        if (math.min(b, t) < near)
                        {
                            near = math.min(b, t);
                            area = b <= t ? Lifts[r].BaseArea : Lifts[r].TopArea;
                        }
                    }
                    return area;
                }
                LiftNow l = lifts[i];
                Lifts.Add(new LiftRow { Lift = l.Key, Base = l.Base, Top = l.Top, BaseArea = End(l.AutoBase, l.Base), TopArea = End(l.AutoTop, l.Top) });
            }
        }

        /// <summary>The areas to draw for the lifts and trails there are and their automatic split into <paramref name="parts"/>.</summary>
        public Resolved Resolve(IReadOnlyList<LiftNow> lifts, IReadOnlyList<TrailNow> trails, int parts)
        {
            var r = new Resolved { LiftBase = new int[lifts.Count], LiftTop = new int[lifts.Count], Trail = new int[trails.Count] };
            if (!Any)
            {
                for (int p = 0; p < parts; p++)
                    r.Areas.Add(new AreaRow { Id = p + 1 });
                for (int l = 0; l < lifts.Count; l++)
                {
                    r.LiftBase[l] = lifts[l].AutoBase;
                    r.LiftTop[l] = lifts[l].AutoTop;
                }
                for (int t = 0; t < trails.Count; t++)
                    r.Trail[t] = trails[t].Auto;
            }
            else
            {
                Update(lifts, parts);
                r.Areas.AddRange(Areas);
                for (int l = 0; l < lifts.Count; l++)
                {
                    long key = lifts[l].Key;
                    LiftRow row = Lifts.Find(q => q.Lift == key && !q.Gone);
                    r.LiftBase[l] = Areas.FindIndex(a => a.Id == row.BaseArea);
                    r.LiftTop[l] = Areas.FindIndex(a => a.Id == row.TopArea);
                }
                for (int t = 0; t < trails.Count; t++)
                    r.Trail[t] = lifts.Count == 0 ? 0 : TrailArea(trails[t], lifts, r);
            }
            r.Ends = new int[r.Areas.Count];
            for (int l = 0; l < lifts.Count; l++)
            {
                r.Ends[r.LiftBase[l]]++;
                r.Ends[r.LiftTop[l]]++;
            }
            return r;
        }

        /// <summary>The area of the lift end nearest to the trail, among the ends in its automatic part (any end when the part has no lift): top to top
        /// station, bottom to bottom station.</summary>
        private static int TrailArea(TrailNow t, IReadOnlyList<LiftNow> lifts, Resolved r)
        {
            int area = 0;
            float near = float.MaxValue;
            for (int pass = 0; pass < 2 && near == float.MaxValue; pass++)
                for (int l = 0; l < lifts.Count; l++)
                {
                    float top = math.distance(lifts[l].Top, t.Top), bottom = math.distance(lifts[l].Base, t.Bottom);
                    if ((pass > 0 || lifts[l].AutoTop == t.Auto) && top < near)
                    {
                        near = top;
                        area = r.LiftTop[l];
                    }
                    if ((pass > 0 || lifts[l].AutoBase == t.Auto) && bottom < near)
                    {
                        near = bottom;
                        area = r.LiftBase[l];
                    }
                }
            return area;
        }
    }
}
