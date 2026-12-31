// RoofSnowRules - the pure rules of the snow on our buildings' roofs (SkiRoofSnowSystem). Linked into tests/BuildingBatch.
// The ground snow at a building sets a target cover (Cover); the roof follows it one step per pass, up and down (RoofState.Step).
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

    /// <summary>How a building's two values are written this pass. Slow: as Normal, and the values sink at most one step (snow of ours in a
    /// save). First: the first pass after a load, on bare ground: snow of ours in the save comes off at once.</summary>
    public enum RoofWrite : byte { None = 0, Normal = 1, Slow = 2, First = 3 }

    /// <summary>One roof of ours between two passes. Old: it stood at the load, and what the save holds is not looked at yet.</summary>
    public struct RoofState
    {
        /// <summary>Our cover, 0 to 255.</summary>
        public int Snow;
        /// <summary>Passes in a row without a measured ground.</summary>
        public int Gap;
        /// <summary>Slow writes left.</summary>
        public int Sink;
        public bool Old;

        /// <summary>One pass. <paramref name="target"/>: RoofSnowRules.Cover, -1 without a measured ground. <paramref name="cityKnown"/>: the
        /// game's own value is known. An old roof takes the cover of its ground at once.</summary>
        public RoofWrite Step(int target, bool cityKnown)
        {
            int before = Snow;
            Gap = target >= 0 ? 0 : math.min(Gap + 1, RoofSnowRules.HoldPasses + 1);
            bool first = Old && (target >= 0 || Gap > RoofSnowRules.HoldPasses);
            Snow = first && target >= 0 ? target : RoofSnowRules.Next(Snow, target, Gap);
            if (first)
            {
                Old = false;
                if (target < 0 || !cityKnown)
                    Sink = 255 / RoofSnowRules.StepPerPass;
            }
            if (Sink > 0)
            {
                Sink--;
                return RoofWrite.Slow;
            }
            return Snow > 0 || before > 0 ? RoofWrite.Normal : first ? RoofWrite.First : RoofWrite.None;
        }
    }

    public static class RoofSnowRules
    {
        /// <summary>Ground snow under this leaves the roof bare, meters (as fallen, the snow map's depth).</summary>
        public const float FromM = 0.02f;
        /// <summary>Ground snow from which the roof is fully white, meters (as fallen).</summary>
        public const float FullM = 0.5f;
        /// <summary>Steps of 255 a roof moves per pass. A pass comes every 256 simulation steps and a day has 262,144: a bare roof is fully white
        /// after 255 passes, about 6 hours of the game's day.</summary>
        public const int StepPerPass = 1;
        /// <summary>Passes a roof keeps its cover without a measured ground. After that the ground counts as bare: nothing measures the snow
        /// in a city without a trail, and the game's own value must take over again.</summary>
        public const int HoldPasses = 32;
        /// <summary>The second value of a roof that counts as bare for the game's Snow flag stays at or under this. In one tick snowfall adds at
        /// most 2 (0.005 x 255, rounded up), so the game does not cross its limit of 15 by itself.</summary>
        public const int BareMax = 10;
        /// <summary>At a load, a roof whiter than the game's own value by more than this holds old snow of ours. The game's random steps
        /// move two buildings apart by less.</summary>
        public const int OldSnowOver = 24;

        /// <summary>The ground of the Ski Bus Station, a static object among the building's sub-objects. It is plowed, the building's roof keeps its snow.</summary>
        public const string PlowedPrefab = "SkiBusStationGround";

        /// <summary>Is this sub-object the plowed part? Both are the index of a prefab entity. <paramref name="plowed"/> 0: that prefab is not loaded.</summary>
        public static bool IsPlowed(int prefab, int plowed) => plowed != 0 && prefab == plowed;

        /// <summary>The two snow values of the plowed part. The two wetness values stay the game's: rain still darkens the asphalt.</summary>
        public static void Plow(ref byte snow, ref byte accumulated) => snow = accumulated = 0;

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

        /// <summary>The roof one pass later: at most StepPerPass toward the target. An unknown target (-1) keeps the roof for HoldPasses, then
        /// the roof goes bare step by step. <paramref name="gap"/>: passes in a row without a target, this one counted.</summary>
        public static int Next(int roof, int target, int gap) =>
            target < 0 && gap <= HoldPasses ? roof : roof + math.clamp(math.max(target, 0) - roof, -StepPerPass, StepPerPass);

        /// <summary>Whether a texel center lies on a building's lot. <paramref name="offset"/>: from the building's center to the texel.
        /// <paramref name="right"/>: the building's local x axis in plan, a unit vector. <paramref name="half"/>: half the lot in meters.</summary>
        public static bool OnLot(float2 offset, float2 right, float2 half) =>
            math.abs(math.dot(offset, right)) <= half.x && math.abs(math.dot(offset, new float2(-right.y, right.x))) <= half.y;

        /// <summary>The game's own value as one roof uses it. <paramref name="city"/> is -1 while no building has shown it yet. Then, and with
        /// a slow write, the roof's value sinks by one step at most.</summary>
        public static int CityFor(int current, int city, bool slow) =>
            slow || city < 0 ? math.max(city, math.max(0, current - StepPerPass)) : city;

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

        /// <summary>Whether a building is written this pass. First: only when the save holds snow of ours that the ground no longer has.</summary>
        public static bool Touch(RoofWrite kind, int current, int city) =>
            kind != RoofWrite.None && (kind != RoofWrite.First || current > city + OldSnowOver);
    }
}
