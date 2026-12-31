// Save-format gate. Run it from the repo root after `dotnet build -t:Compile` in mod/SkiResortMod (SL-A reads the built DLL):
//   dotnet run --project tests\SaveBatch\SaveBatch.csproj -c Release
// It prints `FAIL  where: msg` lines and one SUMMARY line. Environment.ExitCode = failures. Checks:
//   * SL-T the SaveLayouts table: versions 1..n consecutive, bytes strictly growing, each entry's bytes == 1 + its field sizes,
//     the shipped snapshot still verbatim.
//   * SL-L per persisted type: CurrentVersion == last entry. Serialize writes exactly the entry's bytes, version byte first.
//     Deserialize consumes exactly those bytes. Every older version's blob still loads whole.
//   * SL-A the built DLL: every ISerializable / IEmptySerializable type has a SaveLayouts row and exactly one
//     [FormerlySerializedAs] == SaveLayouts.Alias(row). No duplicate alias key, as in UpdateTypeTable :113-121.
//     The saved AQN with any version strips to its own type through DeserializeType :51-65.
//   * SL-AV AssemblyVersion == ModVersion + ".0" (T255); the 1.0.0-1.0.2 saves' Version=1.0.0.0 names still strip to their types.
//   * SL-CL: ChangelogTests. SL-LR: LeftoverTests (a saved record without its object is cleared at a load).
//   * SL-R / SL-S: RulesStampTests (every release line against the table; the 1.0.2 rules stamp across saves).
//   * SL-CV: CustodyVehicleTests (the 1.0.6 marker row; nonzero spares survive save + reload and the touch helpers).
//   * SL-LU: LunchSaveTests (1.1 T351a: a lunch that ends within one job interval before a save leaves no entry after the load).
//   * SL-LS: LiftServiceTests (the 1.1 lift service row; Close lift is bit 0, spares survive save + reload and the touch helper).
//   * SL-TR: TrailLayoutTests (the 1.1 trail rows, the spare rule, ten trails saved / reloaded / deleted / undone).
//   * SL-TN: TrailNumberLayoutTests (T355a: a piste's saved number on the trail; sign, number and spare survive save + reload). SL-LN: LiftNumberLayoutTests.
//   * SL-TF: TrailFeatureLayoutTests (T355c: a park trail's saved features; every field and the spare survive save + reload). SL-SO: SeasonOpenedLayoutTests. SL-OP: OperationsLayoutTests. SL-AK: CannonLayoutTests. SL-TL: TrailLoadLayoutTests. SL-BR: BusRouteLayoutTests. SL-MS: MapSlideLayoutTests. SL-NW: NewsLayoutTests. SL-RC: RecordLayoutTests. SL-ST: SettingLayoutTests. SL-SM: SeasonMonthLayoutTests. SL-AS: TrailSlideLayoutTests.
//   * SL-TS: TrailSnowLayoutTests (the 1.1 per-segment trail snow row 19 and its spare rule, T3).
//   * SL-CR: CoverageLayoutTests (T4: the bowl coverage row; a 20 ha bowl with a tree island saved / reloaded; save growth <= 1 MB).
//   * SL-CN: ConvertedLayoutTests (T5: the conversion mark on an old run area; class byte, link and spare survive save + reload).
//   * SL-AB: AbilityLayoutTests (S2: a resident's lesson progress on the citizen; progress, season, flags and spare survive save + reload).

using System;
using System.Globalization;
using System.IO;

namespace SaveBatch
{
    internal static class Program
    {
        private const int MaxPrinted = 250;
        private static int s_Failures;
        private static long s_Checks;
        private static int s_Printed;

        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            string root = FindRepoRoot();
            if (root == null)
            {
                Console.WriteLine("FAIL  setup: ModularSkiResort root not found (run from the repo root)");
                Environment.ExitCode = 1;
                return 1;
            }
            LayoutTests.Run(Check);
            DllAliasTests.Run(Check, root);
            ChangelogTests.Run(Check, root);
            LeftoverTests.Run(Check, root);   // SL-LR
            RulesStampTests.Run(Check, root);
            PassPlanTests.Run(Check, root);
            CustodyVehicleTests.Run(Check, root);
            LunchSaveTests.Run(Check);
            LiftServiceTests.Run(Check);
            TrailLayoutTests.Run(Check, root);
            TrailNumberLayoutTests.Run(Check, root);   // 1.1 T355a: SL-TN
            LiftNumberLayoutTests.Run(Check, root);   // 1.1.1: SL-LN
            OperationsLayoutTests.Run(Check);   // 1.2: SL-OP
            CannonLayoutTests.Run(Check);   // 1.2: SL-AK
            TrailLoadLayoutTests.Run(Check);   // 1.2: SL-TL
            BusRouteLayoutTests.Run(Check);   // 1.2: SL-BR
            TrailSlideLayoutTests.Run(Check);   // 1.2: SL-AS
            TrailFeatureLayoutTests.Run(Check, root);   // 1.1 T355c: SL-TF
            SeasonOpenedLayoutTests.Run(Check);   // SL-SO
            MapAreaLayoutTests.Run(Check, root);   // SL-MA
            MapSlideLayoutTests.Run(Check);   // SL-MS
            NewsLayoutTests.Run(Check);   // SL-NW
            RecordLayoutTests.Run(Check);   // SL-RC
            SettingLayoutTests.Run(Check, root);   // SL-ST
            SeasonMonthLayoutTests.Run(Check);   // SL-SM
            TrailSnowLayoutTests.Run(Check, root);
            CoverageLayoutTests.Run(Check, root);
            ConvertedLayoutTests.Run(Check);
            AbilityLayoutTests.Run(Check);
            TrailHazardLayoutTests.Run(Check, root);   // 1.1 T354a: SL-HZ
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "SUMMARY  SaveBatch checks={0} failures={1}", s_Checks, s_Failures));
            Environment.ExitCode = s_Failures;
            return s_Failures;
        }

        /// <summary>The ModularSkiResort root: first directory upwards (from the working directory, then the binary) holding
        /// mod/SkiResortMod/SkiResortMod.csproj.</summary>
        private static string FindRepoRoot()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var d = new DirectoryInfo(start);
                while (d != null)
                {
                    if (File.Exists(Path.Combine(d.FullName, "mod", "SkiResortMod", "SkiResortMod.csproj")))
                        return d.FullName;
                    d = d.Parent;
                }
            }
            return null;
        }

        private static bool Check(bool ok, string where, string msg)
        {
            s_Checks++;
            if (!ok)
            {
                s_Failures++;
                if (s_Printed++ < MaxPrinted)
                    Console.WriteLine("FAIL  " + where + ": " + msg);
            }
            return ok;
        }

        internal static void Info(string line) => Console.WriteLine("INFO  " + line);
    }
}
