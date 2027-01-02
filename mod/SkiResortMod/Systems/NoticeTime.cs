// How long a tool's notice stays (pure; tests/TrailBatch TB-PR9). In real seconds: a count of frames is over sooner at a high frame rate.

namespace SkiResortMod.Systems
{
    public static class NoticeTime
    {
        /// <summary>A line at the cursor.</summary>
        public const float ShortS = 4f;
        /// <summary>A notice in the hub.</summary>
        public const float LongS = 5f;

        /// <summary>Both times are UnityEngine.Time.unscaledTime, which runs on while the game is paused.</summary>
        public static bool Shows(float nowS, float saidS, float forS) => nowS - saidS < forS;
    }
}
