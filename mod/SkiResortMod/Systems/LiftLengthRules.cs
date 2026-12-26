// The longest lift of each type, in one table: the lift tool, the T-bar rules and the Resort Planner read it here. The length is the one the hub
// shows for a built lift: along the line from tower to tower, not the plan view. The tool asks before it plans towers, so LineM follows the
// ground the way towers will stand on it. Standing lifts are never asked. Pure (LiftBatch LA-16, LA-17).
// Engine notes: EngineNotes/LiftLineToolSystem.md (The longest lift)

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class LiftLengthRules
    {
        /// <summary>The longest lift of a type, m. Infinity for an unknown type.</summary>
        public static float MaxM(string typeId)
        {
            switch (typeId)
            {
                case "tbar": return TBarRules.MaxLengthM;   // 1,200: a surface lift for one slope, no source for a record
                case "fixedGrip": return 3000f;             // Burfield Quad, Sun Peaks: 9,510 ft = 2,899 m
                case "detachable": return 3500f;            // Slide Brook Express, Sugarbush: 11,012 ft = 3,356 m
                case "gondola": return 6000f;               // Duzici, Turkey: 5,682 m in one section. A mid station starts a new section
                case "tram": return 6000f;                  // Wings of Tatev, Armenia: 5,752 m
                default: return float.PositiveInfinity;
            }
        }

        /// <summary>How long a new line can be that starts on <paramref name="builtM"/> of a built lift. A line between two ends that stand closes a
        /// gap, so only the new part counts and an older, longer lift can always be mended.</summary>
        public static float RoomM(string typeId, float builtM, bool closesGap) => closesGap ? MaxM(typeId) : math.max(0f, MaxM(typeId) - builtM);

        /// <summary>The Resort Planner knows only the straight line between the stations, so it stays this much under the limit.</summary>
        public static float PlannedMaxM(string typeId) => 0.98f * MaxM(typeId);

        /// <summary>The ground is read this far apart, m.</summary>
        public const float StepM = 10f;
        /// <summary>The share added to LineM for what it cannot see: towers of different heights and bumps between them. More with short spans.</summary>
        private static float SpareShare(float maxSpanM) => 0.006f + 0.4f / maxSpanM;

        /// <summary>The length of a lift line of <paramref name="lengthM"/> in plan view. <paramref name="ground"/>: the ground from its first end
        /// on, every StepM. A tower stands where the ground reaches the straight line and where a span gets longer than
        /// <paramref name="maxSpanM"/>, so the line crosses a valley as the type can.</summary>
        public static float LineM(float[] ground, float lengthM, float maxSpanM)
        {
            int n = math.max(1, (int)math.ceil(lengthM / StepM - 1e-3f));
            return Stretch(ground, lengthM, n, 0, n, math.max(maxSpanM, 4f * StepM)) * (1f + SpareShare(maxSpanM));
        }

        /// <summary>The longest plan-view length up to <paramref name="wantedM"/> whose line is at most <paramref name="roomM"/> long.</summary>
        public static float FitM(float[] ground, float wantedM, float maxSpanM, float roomM)
        {
            float hi = math.min(wantedM, math.max(0f, roomM)), lo = 0f, at = hi;
            for (int i = 0; i < 16 && hi - lo > 0.25f; i++)
            {
                float line = LineM(ground, at, maxSpanM);
                if (line <= roomM)
                    lo = at;
                else
                    hi = at;
                if (lo >= hi)
                    break;
                // the length grows nearly in step with the plan view, so the next try is close: two or three do for most ground
                at *= (roomM - 0.1f) / line;
                if (!(at > lo && at < hi) || i > 5)
                    at = 0.5f * (lo + hi);
            }
            return lo;
        }

        private static float2 At(float[] ground, float lengthM, int n, int i)
        {
            float s = i >= n ? lengthM : i * StepM, k = s / StepM;
            int j = math.clamp((int)k, 0, ground.Length - 1), j1 = math.min(j + 1, ground.Length - 1);
            return new float2(s, math.lerp(ground[j], ground[j1], math.saturate(k - j)));
        }

        private static float Stretch(float[] ground, float lengthM, int n, int i, int j, float maxSpanM)
        {
            float2 a = At(ground, lengthM, n, i), b = At(ground, lengthM, n, j);
            if (j - i < 2)
                return math.distance(a, b);
            float run = b.x - a.x;
            bool far = run > maxSpanM;
            int split = -1;
            float over = 0f, best = float.NegativeInfinity;
            int middle = -1;
            for (int k = i + 1; k < j; k++)
            {
                float2 p = At(ground, lengthM, n, k);
                float t = (p.x - a.x) / run, above = p.y - math.lerp(a.y, b.y, t);
                if (above > over)
                {
                    over = above;
                    split = k;
                }
                if (far && t >= 0.25f && t <= 0.75f && above > best)
                {
                    best = above;
                    middle = k;
                }
            }
            if (split < 0)
                split = far ? middle : -1;
            return split < 0 ? math.distance(a, b) : Stretch(ground, lengthM, n, i, split, maxSpanM) + Stretch(ground, lengthM, n, split, j, maxSpanM);
        }
    }
}
