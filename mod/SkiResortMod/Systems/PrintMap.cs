// PrintMap.cs - one printed trail map from its two writers: PrintWork (lines and the names of lifts, trails, bases and peaks) and PosterWork
// (pictograms, road names, the title and the compass). The pictograms choose first, with no name in their way: a place has only the ground
// around it, a name has a whole line. The names keep off them, so the same places are free when the pictograms are drawn.
// Pure code over the caller's buffers, for the Burst job and the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PrintMap
    {
        /// <summary>Runs both writers on one canvas. <paramref name="print"/>.Reserved must be its own buffer (the boxes of the pictograms join
        /// it); <paramref name="poster"/>.Reserved gets the boxes of the names.</summary>
        public static void Run<TB, TI, TF, TP>(ref PrintWork<TB, TI, TF, TP> print, ref PosterWork<TB, TI, TF, TP> poster)
            where TB : struct, PanoramaPasses.IItems<byte>
            where TI : struct, PanoramaPasses.IItems<int>
            where TF : struct, PanoramaPasses.IFloats
            where TP : struct, PanoramaPasses.IItems<uint>
        {
            poster.Printed = 1;
            print.Reserved.Clear();
            for (int i = 0; i < poster.Reserved.Count; i++)
                print.Reserved.Add(poster.Reserved.Get(i));
            poster.PlanBadges(ref print.Reserved);
            print.Run();
            for (int k = 0; k + PrintWork<TB, TI, TF, TP>.BoxStride <= print.OutBoxes.Count; k += PrintWork<TB, TI, TF, TP>.BoxStride)
            {
                float2 c = new float2(print.OutBoxes.Get(k), print.OutBoxes.Get(k + 1)), e = new float2(print.OutBoxes.Get(k + 2), print.OutBoxes.Get(k + 3)), u = math.abs(new float2(print.OutBoxes.Get(k + 4), print.OutBoxes.Get(k + 5)));
                float2 half = new float2(u.x * e.x + u.y * e.y, u.y * e.x + u.x * e.y);
                poster.Reserved.Add(c.x - half.x);
                poster.Reserved.Add(c.y - half.y);
                poster.Reserved.Add(2f * half.x);
                poster.Reserved.Add(2f * half.y);
            }
            poster.Run();
        }
    }
}
