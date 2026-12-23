// Where guests stopped on their walk to a lodge door (SkiRiderSystem.Door.cs, DoorStep.Stalled): the median distance to the door and the
// three places with the most of them, for the day line of the log. A place is a square of PlaceM meters, named by its center on the map.
// Pure: linked into tests/LiftBatch (DoorTests DR-4).

using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class DoorStallNote
    {
        public const float PlaceM = 10f;

        /// <summary>The newest this many are kept.</summary>
        public const int Kept = 512;

        /// <summary>"" without any. x, y of an entry: the map position (x, z). z: meters to the door (MaxValue = the lodge has no door point).</summary>
        public static string Text(IReadOnlyList<float3> stalls)
        {
            if (stalls.Count == 0)
                return "";
            var far = new List<float>();
            var places = new Dictionary<int2, int>();
            foreach (float3 s in stalls)
            {
                if (s.z < float.MaxValue)
                    far.Add(s.z);
                int2 cell = (int2)math.floor(s.xy / PlaceM);
                places[cell] = (places.TryGetValue(cell, out int n) ? n : 0) + 1;
            }
            far.Sort();
            string text = far.Count > 0 ? "median " + far[far.Count / 2].ToString("F0", CultureInfo.InvariantCulture) + " m from the door" : "no door point";
            var order = new List<KeyValuePair<int2, int>>(places);
            order.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : a.Key.x != b.Key.x ? a.Key.x.CompareTo(b.Key.x) : a.Key.y.CompareTo(b.Key.y));
            for (int i = 0; i < order.Count && i < 3; i++)
            {
                float2 c = ((float2)order[i].Key + 0.5f) * PlaceM;
                text += (i == 0 ? ", most at " : ", ") + order[i].Value.ToString(CultureInfo.InvariantCulture) + "x (" +
                        c.x.ToString("F0", CultureInfo.InvariantCulture) + ", " + c.y.ToString("F0", CultureInfo.InvariantCulture) + ")";
            }
            return text;
        }
    }
}
