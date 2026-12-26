// PrintScene.cs - the texts, points and commands of one printed trail map (PrintMap), from the painted view and what the caller knows of the
// ski area. The hub's pictures, the poster and the host build theirs here, so all three print the same map. Managed and pure (no engine
// call); it runs on the painting's thread.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What one printed picture says, in the player's language and units.</summary>
    public sealed class PrintScene
    {
        public struct Trail
        {
            public string Name, Number;   // Number "" = none
            public int Shape, Ink;        // PosterRules.MarkShape, PanoramaPasses.TrailInkOf
            public float3 Color;
            public bool Loop, Pale;       // Pale = a trail of another area
            public bool Dry;              // no snow on it: a thin pale line
        }

        public struct Lift
        {
            public string Name;
            public float2 Base, Top;
            public int Shows;             // PanoramaParts.Lift*
        }

        /// <summary>A base area: the game's name for it, where it is, its height.</summary>
        public struct Base
        {
            public string Name;
            public float2 At;
            public float M;
            public bool Main;
        }

        // ---- the ski area --------------------------------------------------------------------------------------------------------------
        public readonly List<Trail> Trails = new List<Trail>();
        public readonly List<Lift> Lifts = new List<Lift>();
        public readonly List<Base> Bases = new List<Base>();
        /// <summary>The summit and the secondary peaks (x, z, meters, 1 = there is one).</summary>
        public readonly List<float4> Peaks = new List<float4>();
        public string Area = "", Title = "Trail map", Season = "", North = "N";
        /// <summary>The resort stars on the title plate, 0 to 5.</summary>
        public int Stars;
        public Func<float, string> HeightText = m => m.ToString("0");
        public string[] RoadNames = new string[0];
        /// <summary>True: the whole mountain (peaks, road names, compass). The title plate only with Plate.</summary>
        public bool Overview = true, Plate = true, Compass = true;
        /// <summary>With Plate: a plain title in the corner when no sky is free for the plate (a picture without a band has no other title).</summary>
        public bool PlateAlways;
        /// <summary>The bundled hand face opened (the road names use it).</summary>
        public bool Hand;

        // ---- the picture ---------------------------------------------------------------------------------------------------------------
        public int W, H;
        /// <summary>The type size: a share of TypeH (0 = of H).</summary>
        public float Share = PrintRules.PosterShare;
        public int TypeH;
        public float AzDeg;
        /// <summary>The painting's overlay (Overlay with Print 1) and skyline bins.</summary>
        public float[] Lines = new float[0], Spots = new float[0], Horizon, Resort;

        // ---- out ----------------------------------------------------------------------------------------------------------------------
        public readonly List<string> Strings = new List<string>();
        public readonly List<float> Cmd = new List<float>(), Reserved = new List<float>(), Points = new List<float>(), Marks = new List<float>();
        public int LiftSlot, NumSlot, RoadSlot;
        public PosterRules.Lettering Letter;
        public PrintStyle Style;
        public bool Titled;

        /// <summary>The points that may get a label, the higher rank first: the main base, the other bases, the peaks. In an area's picture only
        /// what belongs to its lifts. A peak within a base area's reach is that base's top: no second label.</summary>
        public List<(int Kind, float2 At, float M, string Name)> Candidates()
        {
            var list = new List<(int, float2, float, string)>();
            for (int pass = 0; pass < 2; pass++)
                foreach (Base b in Bases)
                    if (b.Main == (pass == 0) && !string.IsNullOrEmpty(b.Name) && (Overview || Reaches(b.At, true)))
                        list.Add((b.Main ? PointMain : PointBase, b.At, b.M, b.Name));
            foreach (float4 p in Peaks)
                if (p.w > 0f && (Overview || Reaches(p.xy, false)) && !Bases.Exists(b => !string.IsNullOrEmpty(b.Name) && math.distance(b.At, p.xy) < BaseAreaRules.LinkM))
                    list.Add((PointPeak, p.xy, p.z, ""));
            return list;
        }

        private const int PointBase = 0, PointPeak = 1, PointMain = 2;   // PrintWork.Point*

        private bool Reaches(float2 at, bool bottoms) => Lifts.Exists(l =>
            bottoms && PanoramaParts.BaseShown(l.Shows) && math.distance(l.Base, at) < BaseAreaRules.LinkM || PanoramaParts.TopShown(l.Shows) && math.distance(l.Top, at) < BaseAreaRules.LinkM);

        /// <summary>Builds the output. <paramref name="seen"/>: where each of Candidates stands in the picture (PanoramaWork.PlaceOf).</summary>
        public void Build(IReadOnlyList<(int Kind, float2 At, float M, string Name)> points, IReadOnlyList<float4> seen)
        {
            Style = PrintRules.StyleOf(TypeH > 0 ? TypeH : H, Share);
            Letter = PosterRules.LetteringOf(H);
            foreach (Trail t in Trails)
            {
                Strings.Add(t.Pale ? "" : t.Name ?? "");
                Marks.Add(t.Shape);
                Marks.Add(t.Color.x);
                Marks.Add(t.Color.y);
                Marks.Add(t.Color.z);
                Marks.Add(t.Ink);
                Marks.Add(t.Loop ? 1f : 0f);
                Marks.Add(t.Dry ? 1f : 0f);
            }
            LiftSlot = Strings.Count;
            foreach (Lift l in Lifts)
                Strings.Add(l.Shows == PanoramaParts.LiftPale ? "" : (l.Name ?? "").ToUpperInvariant());
            NumSlot = Strings.Count;
            foreach (Trail t in Trails)
                Strings.Add(t.Pale ? "" : t.Number ?? "");
            for (int i = 0; i < points.Count; i++)
            {
                if (seen[i].z < 0.5f || points[i].Kind == PointPeak && seen[i].w < 0.5f)
                    continue;
                Points.Add(points[i].Kind);
                Points.Add(seen[i].x);
                Points.Add(seen[i].y);
                Points.Add(Strings.Count);
                Points.Add(Strings.Count + 1);
                Strings.Add(points[i].Name);
                Strings.Add(HeightText(points[i].M));
            }
            RoadSlot = -1 - RoadNames.Length;   // an area's picture names no road: a slot below 0 has no text
            if (!Overview)
                return;
            RoadSlot = Strings.Count;
            foreach (string n in RoadNames)
                Strings.Add(PosterRules.RoadText(n, Hand));
            float4 comp = new float4(W, 0f, 0f, 0f);
            if (Compass)
            {
                comp = PosterRules.Compass(Cmd, Strings, North, W, AzDeg, Letter.CompassPx);
                Keep(comp);
            }
            if (Plate && PosterRules.Cartouche(Cmd, Strings, Area, Title, Season, W, H, Horizon, Resort, Lines, Spots, comp, out float4 box, Stars))
            {
                Titled = true;
                Keep(box);
            }
            else if (Plate && PlateAlways)
                Keep(PosterRules.TitlePlate(Cmd, Strings, Area, Title, H, W * 0.4f, Stars));
        }

        /// <summary>A box no name may cover (x, y, w, h).</summary>
        public void Keep(float4 b)
        {
            Reserved.Add(b.x);
            Reserved.Add(b.y);
            Reserved.Add(b.z);
            Reserved.Add(b.w);
        }

        public List<float4> Kept()
        {
            var list = new List<float4>();
            for (int i = 0; i + 3 < Reserved.Count; i += 4)
                list.Add(new float4(Reserved[i], Reserved[i + 1], Reserved[i + 2], Reserved[i + 3]));
            return list;
        }

        /// <summary>Where the pictograms' places are in the picture (px), from the painting's place records.</summary>
        public static List<float2> Icons(float[] places, int w, int h)
        {
            var list = new List<float2>();
            for (int i = 0; places != null && i + PanoramaPlaces.OvStride <= places.Length; i += PanoramaPlaces.OvStride)
                if (places[i + 5] > 0.5f)
                    list.Add(new float2(places[i + 1], places[i + 2]) * new float2(w, h) / TrailMapRules.MapUnits);
            return list;
        }
    }
}
