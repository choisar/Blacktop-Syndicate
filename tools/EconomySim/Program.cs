using System;
using System.Globalization;
using System.IO;

namespace Blacktop.Tools.EconomySim
{
    /// <summary>
    /// Usage: dotnet run --project tools/EconomySim -c Release -- [days=30] [seed=20261215] [outDir=.dotnet-build/eval/economy]
    /// Prints the summary table and writes summary.md + daily.csv to outDir.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            int days = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 30;
            ulong seed = args.Length > 1 ? ulong.Parse(args[1], CultureInfo.InvariantCulture) : 20261215UL;
            string outDir = args.Length > 2 ? args[2] : Path.Combine(".dotnet-build", "eval", "economy");

            var results = EconomySimulation.RunMatrix(days, seed);
            string md = EconomySimulation.ToMarkdown(results, days, seed);
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "summary.md"), md);
            File.WriteAllText(Path.Combine(outDir, "daily.csv"), EconomySimulation.ToCsv(results));
            Console.WriteLine(md);
            return 0;
        }
    }
}
