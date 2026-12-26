// RoofSnowRules - the pure rules of the snow on our buildings' roofs (SkiRoofSnowSystem). Linked into tests/BuildingBatch.
// The ground snow at a building sets a target cover (Cover); the roof follows it one step per pass, up and down (Next).
// The game's own value counts when it is higher (Snow). What the game itself would show comes from buildings that are not ours (Own),
// because the value on our roofs also holds what we wrote there before.
// Accumulated is the second value: the season dress and the game's Snow flag read it, so it never stands near the game's limit.
// Burst jobs call these: no managed state here. Engine notes: EngineNotes/SkiRoofSnowSystem.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What the season dress says about a building. Free: the roof snow decides. Held: its area is in season. Waiting: its season is
    /// not known yet after a load, so the second value stays as it is.</summary>
    public enum RoofDress : byte { Free = 0, Held = 1, Waiting = 2 }

    public static class RoofSnowRules
    {
        /// <summary>Ground snow under this leaves the roof bare, meters (as fallen, the snow map's depth).</summary>
        public const float FromM = 0.02f;
        /// <summary>Ground snow from which the roof is fully white, meters (as fallen).</summary>
        public const float FullM = 0.5f;
        /// <summary>Steps of 255 a roof moves per pass. A pass comes every 256 simulation steps and a day has 262,144: a bare roof is fully white
        /// after 255 passes, about 6 hours of the game's day.</summary>
        public const int StepPerPass = 1;
        /// <summary>The second value of a roof that counts as bare for the game's Snow flag stays at or under this. In one tick snowfall adds at
        /// most 2 (0.005 x 255, rounded up), so the game does not cross its limit of 15 by itself.</summary>
        public const int BareMax = 10;
        /// <summary>At a load, a roof whiter than the game's own value by more than this holds old snow of ours. The game's random steps
        /// move two buildings apart by less.</summary>
        public const int OldSnowOver = 24;

        /// <summary>The target cover, 0 to 255, for the ground snow at the building. -1 when the depth is not known.</summary>
        public static int Cover(float depthM)
        {
            if (!math.isfinite(depthM))
                return -1;
            if (depthM < FromM)
                return 0;
            float t = math.saturate((depthM - FromM) / (FullM - FromM));
            return math.max(1, (int)math.round(255f * math.sqrt(t)));
        }

        /// <summary>The roof one pass later: at most StepPerPass toward the target. An unknown target (-1) keeps the roof.</summary>
        public static int Next(int roof, int target) =>
            target < 0 ? roof : roof + math.clamp(target - roof, -StepPerPass, StepPerPass);

        /// <summary>The game's own share of the value that stands on one of our roofs: never more than <paramref name="city"/>, the value on
        /// buildings that are not ours. The rest is snow we wrote, and it must be able to melt while the city is below 0 degrees C.</summary>
        public static int Own(int current, int city) => math.min(current, city);

        /// <summary>The snow to show: ours, or the game's own when that is higher.</summary>
        public static int Snow(int current, int city, int roof) => math.max(Own(current, city), roof);

        /// <summary>The accumulated snow to write. The game's Snow flag is on from 15, and each change of the flag rebuilds the building's
        /// props. So a roof counts as snowy from HoldSnow and as bare again under 15, and the value keeps a margin on both sides:
        /// at least HoldSnow while snowy, at most BareMax while bare. In season (Held) it is always snowy, as the season dress wants it.</summary>
        public static int Accumulated(int current, int city, int roof, RoofDress dress)
        {
            if (dress == RoofDress.Waiting)
                return current;
            int own = Own(current, city);
            bool snowy = dress == RoofDress.Held || own >= SeasonDressRules.GameSnowLimit ||
                         roof >= (current >= SeasonDressRules.GameSnowLimit ? SeasonDressRules.GameSnowLimit : SeasonDressRules.HoldSnow);
            return snowy ? math.max(math.max(own, roof), SeasonDressRules.HoldSnow) : math.max(own, math.min(roof, BareMax));
        }

        /// <summary>Whether a building is written this pass. <paramref name="active"/>: it has snow of ours now or had some at the last pass (the
        /// last write takes it off). <paramref name="firstOfLoad"/>: a save can hold snow of ours that the ground no longer has.</summary>
        public static bool Touch(bool active, bool firstOfLoad, int current, int city) =>
            active || (firstOfLoad && current > city + OldSnowOver);
    }
}
