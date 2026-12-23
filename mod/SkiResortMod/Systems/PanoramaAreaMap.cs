// PanoramaAreaMap.cs - the areas of one ski area as the trail map shows them: the automatic split (PanoramaParts) with the player's edits
// (PanoramaAreaEdits) applied, each area's automatic name, and which trails and lift ends belong to it. Managed and pure; the painting's
// thread and the hub build it, the poster reads it. Also the boxes a name on a printed picture is clicked in.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The automatic split of one geometry. Own: the part of every trail, then of every lift base and top (PanoramaParts.Buffers.Own);
    /// Names: PanoramaParts.NameStride per part.</summary>
    public sealed class PanoramaSplit
    {
        public long Geo;
        public int Parts;
        public float[] Own = new float[0], Names = new float[0];
        /// <summary>PanoramaParts.Elements: what the areas' names and the edits need of the terrain, so both work without it afterwards.</summary>
        public float[] At = new float[0], Ends = new float[0];
        /// <summary>The trails and lifts it was made for, by key: a later split of the same ski area starts from it (KeptFor).</summary>
        public long[] Trails = new long[0], Lifts = new long[0];

        /// <summary>This split for another set of trails and lifts: the part of each one it knows, -1 for a new one.</summary>
        public float[] KeptFor(IReadOnlyList<long> trails, IReadOnlyList<long> lifts)
        {
            var at = new Dictionary<long, int>();
            for (int i = 0; i < Trails.Length; i++)
                at[Trails[i]] = i;
            var own = new float[trails.Count + 2 * lifts.Count];
            for (int i = 0; i < trails.Count; i++)
                own[i] = at.TryGetValue(trails[i], out int k) ? Own[k] : -1f;
            at.Clear();
            for (int i = 0; i < Lifts.Length; i++)
                at[Lifts[i]] = i;
            for (int i = 0; i < lifts.Count; i++)
                for (int end = 0; end < 2; end++)
                    own[trails.Count + 2 * i + end] = at.TryGetValue(lifts[i], out int k) ? Own[Trails.Length + 2 * k + end] : -1f;
            return own;
        }
    }

    public sealed class PanoramaAreaMap
    {
        public struct Area
        {
            public int Id;
            /// <summary>The player's name, null = the automatic one (Auto, Number: 2 = the second of that name, for Empty the area's id).</summary>
            public string Name;
            public PartName Auto;
            public int Number;
            /// <summary>Lift stations in the area; 0 = an empty area: no picture, still a place to move a lift to.</summary>
            public int Ends;
            public bool PictureOff;
            /// <summary>The view the player chose (a step of PanoramaParts.Views), -1 = the automatic one.</summary>
            public int View;
        }

        public readonly List<Area> Areas = new List<Area>();
        public int[] Trail = new int[0], LiftBase = new int[0], LiftTop = new int[0];
        public bool Edited;

        /// <summary>Areas with a picture of their own. One alone is the whole mountain.</summary>
        public int Shown { get; private set; }

        public int IndexOf(int id) => Areas.FindIndex(a => a.Id == id);

        /// <summary>The index of an area that has a picture, else -1.</summary>
        public int PictureOf(int id)
        {
            int k = Shown > 1 ? IndexOf(id) : -1;
            return k >= 0 && Areas[k].Ends > 0 ? k : -1;
        }

        public int ShowsOf(int area, int lift) => PanoramaParts.ShowsOf(LiftBase[lift] == area, LiftTop[lift] == area);

        /// <summary>What changes an area's picture: its trails and lift ends.</summary>
        public long KeyOf(int area)
        {
            long h = 17;
            for (int t = 0; t < Trail.Length; t++)
                h = unchecked(h * 31 + (Trail[t] == area ? 1 : 0));
            for (int l = 0; l < LiftBase.Length; l++)
                h = unchecked(h * 31 + ShowsOf(area, l));
            return h;
        }

        /// <summary>The lifts as the edits see them, with the areas the split puts them in.</summary>
        public static List<PanoramaAreaEdits.LiftNow> LiftsOf(PanoramaSplit s)
        {
            var list = new List<PanoramaAreaEdits.LiftNow>();
            int nt = s.Trails.Length;
            for (int l = 0; l < s.Lifts.Length; l++)
                list.Add(new PanoramaAreaEdits.LiftNow { Key = s.Lifts[l], Base = Plan(s, nt + 2 * l), Top = Plan(s, nt + 2 * l + 1), AutoBase = (int)s.Own[nt + 2 * l], AutoTop = (int)s.Own[nt + 2 * l + 1] });
            return list;
        }

        private static float2 Plan(PanoramaSplit s, int element) => new float2(s.At[element * PanoramaParts.AtStride], s.At[element * PanoramaParts.AtStride + 2]);

        /// <summary>The areas to show. <paramref name="edits"/> is brought up to date with the lifts there are (give a copy to keep the saved rows).</summary>
        public static PanoramaAreaMap Of(PanoramaSplit s, PanoramaAreaEdits edits)
        {
            List<PanoramaAreaEdits.LiftNow> lifts = LiftsOf(s);
            var trails = new List<PanoramaAreaEdits.TrailNow>();
            for (int t = 0; t < s.Trails.Length; t++)
                trails.Add(new PanoramaAreaEdits.TrailNow { Top = new float2(s.Ends[4 * t], s.Ends[4 * t + 1]), Bottom = new float2(s.Ends[4 * t + 2], s.Ends[4 * t + 3]), Auto = (int)s.Own[t] });
            PanoramaAreaEdits.Resolved r = edits.Resolve(lifts, trails, s.Parts);
            var m = new PanoramaAreaMap { Trail = r.Trail, LiftBase = r.LiftBase, LiftTop = r.LiftTop, Edited = edits.Any };
            // the areas with something in them, numbered without gaps for the names
            var dense = new int[r.Areas.Count];
            int used = 0;
            for (int a = 0; a < dense.Length; a++)
                dense[a] = r.Ends[a] > 0 || Array.IndexOf(r.Trail, a) >= 0 ? used++ : -1;
            float[] names = s.Names;
            var at = new int[used];
            for (int k = 0; k < used; k++)
                at[k] = k;
            if (edits.Any && used > 0)
            {
                var own = new float[trails.Count + 2 * lifts.Count];
                for (int t = 0; t < trails.Count; t++)
                    own[t] = dense[r.Trail[t]];
                for (int l = 0; l < lifts.Count; l++)
                {
                    own[trails.Count + 2 * l] = dense[r.LiftBase[l]];
                    own[trails.Count + 2 * l + 1] = dense[r.LiftTop[l]];
                }
                PlaceFloats Of(IEnumerable<float> v) => new PlaceFloats { L = new List<float>(v) };
                PlaceFloats where = Of(s.At), now = Of(own), tmp = Of(new float[0]), named = Of(new float[0]);
                PanoramaParts.OrderAndName(ref where, ref now, trails.Count, used, ref tmp, ref named);
                names = named.L.ToArray();
                for (int e = 0; e < own.Length; e++)
                    at[(int)own[e]] = (int)now.L[e];
            }
            for (int a = 0; a < dense.Length; a++)
            {
                PanoramaAreaEdits.AreaRow row = r.Areas[a];
                int k = dense[a] < 0 ? -1 : at[dense[a]] * PanoramaParts.NameStride;
                bool has = k >= 0 && k + 1 < names.Length;
                m.Areas.Add(new Area { Id = row.Id, Name = row.Name, Auto = has ? (PartName)(int)names[k] : PartName.Empty, Number = has ? (int)names[k + 1] : row.Id, Ends = r.Ends[a], PictureOff = row.PictureOff, View = row.View });
                m.Shown += r.Ends[a] > 0 ? 1 : 0;
            }
            return m;
        }
    }

    /// <summary>Where a printed name is clicked: up to ClickParts turned boxes per name (a name along a bent line has one box per few letters).</summary>
    public static class PrintClicks
    {
        public const int ClickParts = 3;

        public struct Box
        {
            public float2 Center, Half;
            public float AngleDeg;
            /// <summary>The name's place in PrintWork.OutNames, or -1 - k for point k of PrintWork.Points.</summary>
            public int Owner;
        }

        /// <summary><paramref name="boxes"/>: PrintWork.OutBoxes, <paramref name="stride"/> floats each.</summary>
        public static List<Box> Of(float[] boxes, int stride)
        {
            var list = new List<Box>();
            for (int at = 0; at + stride <= boxes.Length;)
            {
                int owner = (int)boxes[at + 6], n = 1;
                while (at + (n + 1) * stride <= boxes.Length && (int)boxes[at + n * stride + 6] == owner)
                    n++;
                if (n <= ClickParts)
                    for (int i = 0; i < n; i++)
                        list.Add(One(boxes, at + i * stride, owner));
                else
                    for (int part = 0; part < ClickParts; part++)
                    {
                        int from = part * n / ClickParts, to = (part + 1) * n / ClickParts - 1;
                        list.Add(Join(One(boxes, at + from * stride, owner), One(boxes, at + to * stride, owner), boxes, at, stride, from, to));
                    }
                at += n * stride;
            }
            return list;
        }

        private static Box One(float[] b, int at, int owner) =>
            new Box { Center = new float2(b[at], b[at + 1]), Half = new float2(b[at + 2], b[at + 3]), AngleDeg = math.degrees(math.atan2(b[at + 5], b[at + 4])), Owner = owner };

        /// <summary>The box along the way from one box to another that holds both and what lies between.</summary>
        private static Box Join(Box a, Box z, float[] all, int at, int stride, int from, int to)
        {
            float2 d = z.Center - a.Center;
            if (math.length(d) < 1e-3f)
                return a;
            float2 u = math.normalize(d), v = new float2(-u.y, u.x), mid = 0.5f * (a.Center + z.Center);
            float lo = 0f, hi = 0f;
            for (int i = from; i <= to; i++)
            {
                float side = math.dot(new float2(all[at + i * stride], all[at + i * stride + 1]) - mid, v);
                lo = math.min(lo, side);
                hi = math.max(hi, side);
            }
            // upside down to the reader's eye: the same box, half a turn on
            float angle = math.degrees(math.atan2(u.y, u.x));
            return new Box { Center = mid + v * 0.5f * (lo + hi), Half = new float2(0.5f * math.length(d) + a.Half.x, a.Half.y + 0.5f * (hi - lo)), AngleDeg = angle > 90f ? angle - 180f : angle < -90f ? angle + 180f : angle, Owner = a.Owner };
        }
    }
}
