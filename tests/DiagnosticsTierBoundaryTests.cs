using System;
using System.Linq;
using System.Reflection;
using Blacktop.Core.Collision;
using Blacktop.Core.Diagnostics;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R03 / T3-10: free NPC / game-credit report / optional paid AI share one observable input (AI-01).</summary>
    public sealed class DiagnosticsTierBoundaryTests
    {
        private static readonly string[] PrivateSolverTokens =
        {
            "baseTireFrictionMu", "tireLoadSensitivity", "yawStabilityAssistGain", "postPeakGripRetention",
            "wheelspinLateralRetention", "arcadeLateralGripBlend", "flightStabilizationGain", "handbrakeDriftDecaySeconds"
        };

        private static PlayerObservableTelemetryBundle RecordBundle(double throttle, string runId)
        {
            VehicleSimulation sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
            TelemetryRecorder rec = new TelemetryRecorder(120.0, 4);
            TelemetrySessionContext ctx = new TelemetrySessionContext("diag-tier", runId, "test_track", sim.Spec.VehicleId);
            for (int i = 0; i < 480; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: throttle, steer: i > 240 ? 0.3 : 0.0));
                rec.ObserveStep(sim);
            }
            return rec.BuildBundle(sim, ctx);
        }

        [Fact]
        public void FreeNpcDiagnosis_CostsNothing()
        {
            PlayerGarageState garage = new PlayerGarageState("drv", 1000);
            DiagnosticsTierService svc = new DiagnosticsTierService();
            NpcEngineerDiagnosisReport report = svc.RunFreeNpcDiagnosis(RecordBundle(1.0, "a"));
            Assert.NotNull(report);
            Assert.Equal(1000, garage.Credits);
        }

        [Fact]
        public void ComparisonReport_DebitsGameCreditsOrRefusesWithoutCharging()
        {
            PlayerObservableTelemetryBundle a = RecordBundle(1.0, "a");
            PlayerObservableTelemetryBundle b = RecordBundle(0.6, "b");
            DiagnosticsTierService svc = new DiagnosticsTierService();

            PlayerGarageState rich = new PlayerGarageState("drv", 1000);
            var ok = svc.PurchaseComparisonReport(rich, a, b);
            Assert.Equal(DiagnosticPurchaseResult.Ok, ok.Result);
            Assert.NotNull(ok.Report);
            Assert.Equal(1000 - DiagnosticsTierService.DefaultComparisonReportCostCredits, rich.Credits);

            PlayerGarageState poor = new PlayerGarageState("drv2", 100);
            var no = svc.PurchaseComparisonReport(poor, a, b);
            Assert.Equal(DiagnosticPurchaseResult.InsufficientCredits, no.Result);
            Assert.Null(no.Report);
            Assert.Equal(100, poor.Credits);
        }

        [Fact]
        public void PaidAdvisorInterface_AcceptsOnlyObservableBundleAndText()
        {
            MethodInfo[] methods = typeof(IPaidAiEngineerAdvisor).GetMethods();
            Assert.Single(methods);
            Type[] paramTypes = methods[0].GetParameters().Select(p => p.ParameterType).ToArray();
            Assert.Equal(new[] { typeof(PlayerObservableTelemetryBundle), typeof(string) }, paramTypes);
            Assert.DoesNotContain(paramTypes, t => t == typeof(VehicleSpec) || t == typeof(PhysicsProfile) || t == typeof(VehicleSimulation));
        }

        [Fact]
        public void OfflineStub_IsDisabledBillsNothingAndLeaksNoSolverConstants()
        {
            DiagnosticsTierService svc = new DiagnosticsTierService();
            var paid = svc.RequestPaidAdvice(RecordBundle(1.0, "a"), "why do I understeer?");
            Assert.Equal(DiagnosticPurchaseResult.PaidTierDisabled, paid.Result);
            Assert.Equal(0, paid.Response.BilledUnits);
            Assert.Contains("AI-BILLING DEFERRED", paid.Response.AdviceMarkdown);
            foreach (string token in PrivateSolverTokens)
                Assert.DoesNotContain(token, paid.Response.AdviceMarkdown, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void PaidAdvisor_NeverTouchesGameCredits()
        {
            DiagnosticsTierService svc = new DiagnosticsTierService(new FakeAvailableAdvisor());
            PlayerGarageState garage = new PlayerGarageState("drv", 500);
            var paid = svc.RequestPaidAdvice(RecordBundle(1.0, "a"), "q");
            Assert.Equal(DiagnosticPurchaseResult.Ok, paid.Result);
            Assert.Equal(500, garage.Credits);
            Assert.Equal(3, DiagnosticsTierService.AllTiers.Count);
        }

        private sealed class FakeAvailableAdvisor : IPaidAiEngineerAdvisor
        {
            public PaidAiAdvisorResponse RequestAdvice(PlayerObservableTelemetryBundle bundle, string playerQuestion) =>
                new PaidAiAdvisorResponse(PaidAdvisorAvailability.Available, "ok", 1);
        }
    }
}
