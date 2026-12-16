using System;
using System.Globalization;
using System.IO;

namespace Blacktop.Tools.EconomySim
{
    /// <summary>
    /// Usage: dotnet run --project tools/EconomySim -c Release -- [days=30] [seed=20261215] [outDir=.dotnet-build/eval/economy]
    /// Runs every BalanceCandidate; writes summary_{id}.md, comparison.md and daily.csv to outDir.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            int days = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 30;
            ulong seed = args.Length > 1 ? ulong.Parse(args[1], CultureInfo.InvariantCulture) : 20261215UL;
            string outDir = args.Length > 2 ? args[2] : Path.Combine(".dotnet-build", "eval", "economy");

            Directory.CreateDirectory(outDir);
            var csv = new System.Text.StringBuilder();
            foreach (var c in BalanceCandidate.All)
            {
                var results = EconomySimulation.RunMatrix(days, seed, c);
                string md = EconomySimulation.ToMarkdown(results, days, seed);
                File.WriteAllText(Path.Combine(outDir, $"summary_{c.Id}.md"), md);
                string part = EconomySimulation.ToCsv(results);
                csv.Append(csv.Length == 0 ? part : part.Substring(part.IndexOf('\n') + 1));
                Console.WriteLine($"## {c.DisplayName}");
                Console.WriteLine(md);
            }
            File.WriteAllText(Path.Combine(outDir, "daily.csv"), csv.ToString());
            string comparison = EconomySimulation.ToComparisonMarkdown(days, seed);
            File.WriteAllText(Path.Combine(outDir, "comparison.md"), comparison);
            Console.WriteLine("## 후보 비교");
            Console.WriteLine(comparison);
            string recovery = EconomySimulation.ToRecoveryTableMarkdown(200.0, 25.0);
            File.WriteAllText(Path.Combine(outDir, "recovery.md"), recovery);
            Console.WriteLine("## 회복 속도");
            Console.WriteLine(recovery);
            return 0;
        }
    }
}
