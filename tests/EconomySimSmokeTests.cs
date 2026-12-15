using System.Linq;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Tools.EconomySim;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R10 / T4-11: the headless economy simulator is deterministic and reflects core rules.</summary>
    public sealed class EconomySimSmokeTests
    {
        [Fact]
        public void SameSeed_SameReport()
        {
            string a = EconomySimulation.ToCsv(EconomySimulation.RunMatrix(10, 42));
            string b = EconomySimulation.ToCsv(EconomySimulation.RunMatrix(10, 42));
            Assert.Equal(a, b);
            Assert.NotEqual(a, EconomySimulation.ToCsv(EconomySimulation.RunMatrix(10, 43)));
        }

        [Fact]
        public void Matrix_CoversAllPersonasAndVehicles_AndRespectsCoreInvariants()
        {
            var results = EconomySimulation.RunMatrix(20, 7);
            Assert.Equal(Persona.Defaults.Count * VehicleRosterCatalog.All.Count, results.Count);

            foreach (var r in results.Where(r => r.Persona.Id == "safe"))
            {
                // Civilian bumps only: INS-01 says this never raises insurance risk.
                Assert.All(r.Days, d => Assert.Equal(0.0, d.RiskScore));
                Assert.Equal(InsuranceRiskTier.Low, r.Days.Last().Tier);
            }

            double pvpPeak = results.Where(r => r.Persona.Id == "pvp").Max(r => r.Days.Max(d => d.RiskScore));
            Assert.True(pvpPeak > 0.0);

            string md = EconomySimulation.ToMarkdown(results, 20, 7);
            Assert.Contains("| 페르소나 |", md);
        }
    }
}
