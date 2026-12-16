// The slide's proportions, its course across the trail and the cloud's path on that course. Pure: System + Unity.Mathematics,
// linked into tests/ResortBatch (AV-L1..L5) and tests/TrailBatch (through AvalancheLookRules).
// A slide reads as one only when it is long and narrow and runs down the fall line: every width is capped (at most 50 m and a third
// of the length; Schweizer and Luetschg, ISSW 2000), the center line leaves the spine down the fall line inside the walls (CenterLine),
// and the powder cloud runs on that center line (CloudCourse). The look stays in the trail's spine frame: Distance and Edge read the
// offset from the center line. The why, the sources and the rejected designs: EngineNotes/AvalancheSlabRules.md.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class AvalancheSlabRules
    {
        public const float WidthMaxM = 50f;          // the median width of human-triggered slabs (Schweizer and Luetschg, ISSW 2000)
        public const float LengthPerWidth = 3f;      // their median overall length is about three times the width (same source)
        public const float DepositFan = 1.2f;        // the deposit fans this much wider than the track
        public const float MinAspect = LengthPerWidth / DepositFan;   // 2.5: the length over the widest part, at least
        public const float HalfMinM = 8f;            // a slide never narrower than 16 m (the cap; a narrow trail keeps its own walls)
        public const float CapWobble = 0.15f;        // a capped side wobbles in by up to this share of the cap (never a straight cut)
        public const float ControlLengthM = 150f;    // a controlled release crown to toe, when the trail allows
        public const float MaxFallAngleDeg = 20f;    // the gate: the slide's course at most this far off the fall line
        public const float MaxDrift = 1.2f;          // the center line drifts at most this many m across per m along (50 degrees off the spine)
        public const float DriftSmoothM = 10f;       // the fall line's slope is averaged over +-this along the spine (terrain noise)
        public const float WallInsetM = 4.5f;        // = TrailRibbonRules.DebrisSideMaxInsetM: the center keeps the slide this far off the walls
        public const float CloudStepM = 20f;         // the cloud path's points along the slide's course

        /// <summary>The slab's and the track's half width cap (m) on a slide <paramref name="lengthM"/> long (crown to toe).</summary>
        public static float HalfCap(float lengthM) =>
            math.max(HalfMinM, math.min(0.5f * WidthMaxM, 0.5f * math.max(0f, lengthM) / LengthPerWidth));

        /// <summary>The deposit's half width cap (m): the track's, fanned out.</summary>
        public static float DepositHalfCap(float lengthM) => DepositFan * HalfCap(lengthM);

        /// <summary>The gate: a slide <paramref name="lengthM"/> long (crown to toe), <paramref name="widestM"/> wide at its widest, whose
        /// course runs <paramref name="angleDeg"/> off the fall line, reads as a slide (long, narrow, downhill).</summary>
        public static bool ReadsAsSlide(float lengthM, float widestM, float angleDeg) =>
            lengthM >= MinAspect * widestM - 1e-3f && angleDeg <= MaxFallAngleDeg;

        /// <summary>The angle (degrees) between a plan direction and the fall line's plan direction (both any length; 90 for a zero one).</summary>
        public static float AngleDeg(float2 dir, float2 fall)
        {
            float a = math.length(dir), b = math.length(fall);
            if (a < 1e-6f || b < 1e-6f)
                return 90f;
            return math.degrees(math.acos(math.clamp(math.dot(dir, fall) / (a * b), -1f, 1f)));
        }

        /// <summary>The center line's drift (m across per m along) at one sample: the terrain's downhill direction split into
        /// <paramref name="along"/> (down the spine) and <paramref name="across"/> (toward +offset). None where the spine does not run
        /// downhill or the ground is flat.</summary>
        public static float Drift(float along, float across)
        {
            float g = math.sqrt(along * along + across * across);
            if (!(g > 1e-3f) || !(along > 0.05f * g))
                return 0f;
            return math.clamp(across / along, -MaxDrift, MaxDrift);
        }

        /// <summary>The slide's center line (offset from the spine, m) at samples <paramref name="stepM"/> apart along the spine: the fall
        /// line's drift per sample (Drift of <paramref name="along"/> / <paramref name="across"/>, averaged over +-DriftSmoothM), integrated
        /// from a start that centers the whole course on the spine, each sample kept within +-<paramref name="room"/> (the walls less the
        /// slide's half width and the inset). Null for no samples.</summary>
        public static float[] CenterLine(float[] along, float[] across, float[] room, float stepM)
        {
            int n = along == null ? 0 : along.Length;
            if (n == 0 || across == null || room == null || across.Length != n || room.Length != n || !(stepM > 0f))
                return null;
            var drift = new float[n];
            for (int i = 0; i < n; i++)
                drift[i] = Drift(along[i], across[i]);
            int w = math.max(0, (int)math.round(DriftSmoothM / stepM));
            var smooth = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                int count = 0;
                for (int j = math.max(0, i - w); j <= math.min(n - 1, i + w); j++)
                {
                    sum += drift[j];
                    count++;
                }
                smooth[i] = sum / count;
            }
            // the free course from 0, then its start shifted so the course is centered on the spine
            float c = 0f, lo = 0f, hi = 0f;
            for (int i = 1; i < n; i++)
            {
                c += 0.5f * (smooth[i - 1] + smooth[i]) * stepM;
                lo = math.min(lo, c);
                hi = math.max(hi, c);
            }
            var line = new float[n];
            line[0] = Keep(-0.5f * (lo + hi), room[0]);
            for (int i = 1; i < n; i++)
                line[i] = Keep(line[i - 1] + 0.5f * (smooth[i - 1] + smooth[i]) * stepM, room[i]);
            return line;
        }

        private static float Keep(float c, float room)
        {
            float r = math.max(0f, room);
            return math.clamp(c, -r, r);
        }

        /// <summary>The center line's offset at arc <paramref name="atM"/>: <paramref name="center"/> sampled every <paramref name="stepM"/>
        /// from <paramref name="fromM"/>, linear between, held at its ends; 0 without one (the spine).</summary>
        public static float CenterAt(float[] center, float fromM, float stepM, float atM)
        {
            if (center == null || center.Length == 0 || !(stepM > 0f))
                return 0f;
            if (center.Length == 1)
                return center[0];
            float x = math.clamp((atM - fromM) / stepM, 0f, center.Length - 1);
            int i = math.min((int)x, center.Length - 2);
            return math.lerp(center[i], center[i + 1], x - i);
        }

        /// <summary>The cloud's path on the slide's course as (arc, offset) pairs: the crown, every <paramref name="stepM"/>, the toe last,
        /// each on the center line (CenterAt). Empty for no slide.</summary>
        public static float2[] CloudCourse(float crownM, float toM, float stepM, float[] center, float fromM, float centerStepM)
        {
            if (!(toM > crownM) || !(stepM > 0f))
                return new float2[0];
            int n = (int)math.ceil((toM - crownM) / stepM) + 1;
            var pts = new float2[n];
            for (int i = 0; i < n; i++)
            {
                float s = i == n - 1 ? toM : crownM + i * stepM;
                pts[i] = new float2(s, CenterAt(center, fromM, centerStepM, s));
            }
            return pts;
        }

        /// <summary>The center line's room at an arc: the half width less the inset and the slide's half (the deposit's, the widest).</summary>
        public static float Room(float halfM, float lengthM) => math.max(0f, halfM - WallInsetM - DepositHalfCap(lengthM));
    }
}
