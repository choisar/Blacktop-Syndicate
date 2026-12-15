using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blacktop.Core.Collision;
using Blacktop.Core.Diagnostics;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class NpcEngineerDiagnosticsTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static readonly string[] ForbiddenSolverConstants =
        {
            "baseTireFrictionMu",
            "tireLoadSensitivity",
            "yawStabilityAssistGain",
            "postPeakGripRetention",
            "wheelspinLateralRetention",
            "yawStabilityDeadzoneDeg",
            "arcadeLateralGripBlend",
            "flightStabilizationGain",
            "handbrakeDriftDecaySeconds"
        };

        private static VehicleSimulation CreateSettledSim(VehicleSetup setup, PhysicsProfile? profile = null)
        {
            var sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                setup,
                profile ?? PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

            for (int i = 0; i < 120; i++)
                sim.Step(new VehicleInputFrame(brake: 0.6), Dt);

            return sim;
        }

        private static PlayerObservableTelemetryBundle RunBrakingBundle(double brakeBiasFront, string runId)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.BrakeBiasFront = brakeBiasFront;

            VehicleSimulation sim = CreateSettledSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var recorder = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("diag-brake", runId, "test_track", sim.Spec.VehicleId);

            for (int i = 0; i < 720; i++)
            {
                if (sim.Step(new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false), Dt).SpeedKph >= 120.0)
                    break;
            }

            for (int i = 0; i < 480; i++)
            {
                VehiclePhysicalState s = sim.Step(new VehicleInputFrame(brake: 0.85, requestElectronicAssists: false), Dt);
                recorder.ObserveStep(sim);
                if (s.SpeedKph < 1.5)
                    break;
            }

            return recorder.BuildBundle(sim, ctx);
        }

        private static PlayerObservableTelemetryBundle RunAccelerationBundle(double finalDriveRatio, string runId)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FinalDriveRatio = finalDriveRatio;

            VehicleSimulation sim = CreateSettledSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var recorder = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("diag-gear", runId, "test_track", sim.Spec.VehicleId);

            for (int i = 0; i < 120 * 6; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false), Dt);
                recorder.ObserveStep(sim);
            }

            return recorder.BuildBundle(sim, ctx);
        }

        private static PlayerObservableTelemetryBundle RunCorneringArbBundle(double frontArb, double rearArb, string runId)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FrontAntiRollStiffnessNPerM = frontArb;
            setup.RearAntiRollStiffnessNPerM = rearArb;

            VehicleSimulation sim = CreateSettledSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var recorder = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("diag-arb", runId, "test_track", sim.Spec.VehicleId);

            for (int i = 0; i < 420; i++)
                sim.Step(new VehicleInputFrame(throttle: 0.72), Dt);

            for (int i = 0; i < 300; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.36, steer: 0.40), Dt);
                recorder.ObserveStep(sim);
            }

            return recorder.BuildBundle(sim, ctx);
        }

        private static void AssertReportInvariantsAndNoSolverLeak(NpcEngineerDiagnosisReport report)
        {
            Assert.NotNull(report);
            Assert.False(string.IsNullOrWhiteSpace(report.VehicleId));
            Assert.False(string.IsNullOrWhiteSpace(report.ProfileId));
            Assert.False(string.IsNullOrWhiteSpace(report.OverallSummary));
            Assert.False(string.IsNullOrWhiteSpace(report.DriverVsMachineNote));
            Assert.NotEmpty(report.Findings);

            AssertNoForbiddenTokens(report.OverallSummary);
            AssertNoForbiddenTokens(report.DriverVsMachineNote);

            foreach (DiagnosticFinding f in report.Findings)
            {
                Assert.False(string.IsNullOrWhiteSpace(f.Code));
                Assert.False(string.IsNullOrWhiteSpace(f.Subsystem));
                Assert.False(string.IsNullOrWhiteSpace(f.ObservedSymptom));
                Assert.NotEmpty(f.ProbableCauses);
                Assert.NotEmpty(f.SuggestedDirections);
                Assert.False(string.IsNullOrWhiteSpace(f.UncertaintyNote));

                AssertNoForbiddenTokens(f.ObservedSymptom);
                AssertNoForbiddenTokens(f.UncertaintyNote);
                foreach (string cause in f.ProbableCauses)
                {
                    Assert.False(string.IsNullOrWhiteSpace(cause));
                    AssertNoForbiddenTokens(cause);
                }
                foreach (string dir in f.SuggestedDirections)
                {
                    Assert.False(string.IsNullOrWhiteSpace(dir));
                    AssertNoForbiddenTokens(dir);
                }
            }
        }

        private static void AssertNoForbiddenTokens(string text)
        {
            foreach (string token in ForbiddenSolverConstants)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string FindRepoRoot()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "BlacktopSyndicate.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not locate repository root containing BlacktopSyndicate.sln.");
        }

        [Fact]
        public void Analyze_IsBitwiseStringIdenticalAcrossRepeatedRuns()
        {
            PlayerObservableTelemetryBundle bundleA = RunCorneringArbBundle(2000.0, 58000.0, "det-run");
            PlayerObservableTelemetryBundle bundleB = RunCorneringArbBundle(2000.0, 58000.0, "det-run");

            NpcEngineerDiagnosisReport first = NpcEngineerDiagnosticEngine.Analyze(bundleA);
            NpcEngineerDiagnosisReport second = NpcEngineerDiagnosticEngine.Analyze(bundleA);
            NpcEngineerDiagnosisReport third = NpcEngineerDiagnosticEngine.Analyze(bundleB);

            AssertReportsEqual(first, second);
            AssertReportsEqual(first, third);
        }

        private static void AssertReportsEqual(NpcEngineerDiagnosisReport expected, NpcEngineerDiagnosisReport actual)
        {
            Assert.Equal(expected.VehicleId, actual.VehicleId);
            Assert.Equal(expected.ProfileId, actual.ProfileId);
            Assert.Equal(expected.AnalyzedSampleCount, actual.AnalyzedSampleCount);
            Assert.Equal(expected.OverallSummary, actual.OverallSummary);
            Assert.Equal(expected.DriverVsMachineNote, actual.DriverVsMachineNote);
            Assert.Equal(expected.Findings.Count, actual.Findings.Count);

            for (int i = 0; i < expected.Findings.Count; i++)
            {
                DiagnosticFinding e = expected.Findings[i];
                DiagnosticFinding a = actual.Findings[i];
                Assert.Equal(e.Code, a.Code);
                Assert.Equal(e.Subsystem, a.Subsystem);
                Assert.Equal(e.Severity, a.Severity);
                Assert.Equal(e.ObservedSymptom, a.ObservedSymptom);
                Assert.Equal(e.UncertaintyNote, a.UncertaintyNote);
                Assert.Equal(e.ProbableCauses, a.ProbableCauses);
                Assert.Equal(e.SuggestedDirections, a.SuggestedDirections);
            }
        }

        [Fact]
        public void HeavyFrontBrakeBias_DetectsFrontLockupBias()
        {
            PlayerObservableTelemetryBundle bundle = RunBrakingBundle(0.78, "front-bias-78");
            Assert.True(bundle.Summary.FrontBrakeLockSampleCount > bundle.Summary.RearBrakeLockSampleCount);

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            DiagnosticFinding? frontBiasFinding = report.Findings.FirstOrDefault(f => f.Code == "BRK-FRONT-LOCK-BIAS");
            Assert.NotNull(frontBiasFinding);
            Assert.Equal("Brakes", frontBiasFinding!.Subsystem);
            Assert.True(frontBiasFinding.Severity >= DiagnosticSeverity.Warning);
            Assert.Contains("78.0%", frontBiasFinding.ObservedSymptom, StringComparison.Ordinal);
        }

        [Fact]
        public void HeavyRearBrakeBias_DetectsRearLockupBias()
        {
            PlayerObservableTelemetryBundle bundle = RunBrakingBundle(0.42, "rear-bias-42");
            Assert.True(bundle.Summary.RearBrakeLockSampleCount > bundle.Summary.FrontBrakeLockSampleCount);

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            DiagnosticFinding? rearBiasFinding = report.Findings.FirstOrDefault(f => f.Code == "BRK-REAR-LOCK-BIAS");
            Assert.NotNull(rearBiasFinding);
            Assert.Equal("Brakes", rearBiasFinding!.Subsystem);
            Assert.True(rearBiasFinding.Severity >= DiagnosticSeverity.Warning);
            Assert.Contains("42.0%", rearBiasFinding.ObservedSymptom, StringComparison.Ordinal);
        }

        [Fact]
        public void ShortGearing_DetectsTractionAndGearingFindings()
        {
            PlayerObservableTelemetryBundle bundle = RunAccelerationBundle(4.35, "short-435");
            Assert.True(bundle.Summary.RearWheelspinSampleCount > 0);

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            Assert.Contains(report.Findings, f => f.Subsystem == "Drivetrain" && f.Code == "DRV-REAR-WHEELSPIN");
            Assert.Contains(report.Findings, f => f.Subsystem == "Drivetrain" && f.Code == "DRV-SHORT-GEARING");
        }

        [Fact]
        public void RearStiffVsFrontStiffArb_DiagnosesBalanceAndProducesComparisonDeltasAndMarkdown()
        {
            PlayerObservableTelemetryBundle frontStiffBundle = RunCorneringArbBundle(58000.0, 2000.0, "arb-front-stiff");
            PlayerObservableTelemetryBundle rearStiffBundle = RunCorneringArbBundle(2000.0, 58000.0, "arb-rear-stiff");

            NpcEngineerDiagnosisReport understeerReport = NpcEngineerDiagnosticEngine.Analyze(frontStiffBundle);
            NpcEngineerDiagnosisReport oversteerReport = NpcEngineerDiagnosticEngine.Analyze(rearStiffBundle);

            AssertReportInvariantsAndNoSolverLeak(understeerReport);
            AssertReportInvariantsAndNoSolverLeak(oversteerReport);

            Assert.Contains(understeerReport.Findings, f => f.Code == "BAL-UNDERSTEER" && f.Subsystem == "ChassisBalance");
            Assert.Contains(oversteerReport.Findings, f => f.Code == "BAL-OVERSTEER" && f.Subsystem == "ChassisBalance" && f.Severity >= DiagnosticSeverity.Warning);

            StandardizedComparisonReport comparison = StandardizedTelemetryReportBuilder.Compare(
                frontStiffBundle,
                rearStiffBundle,
                "FrontStiff_58000_2000",
                "RearStiff_2000_58000");

            StandardizedComparisonReport comparisonRepeat = StandardizedTelemetryReportBuilder.Compare(
                frontStiffBundle,
                rearStiffBundle,
                "FrontStiff_58000_2000",
                "RearStiff_2000_58000");

            Assert.Equal(comparison.MarkdownSummary, comparisonRepeat.MarkdownSummary);
            Assert.Equal("FrontStiff_58000_2000", comparison.BaselineLabel);
            Assert.Equal("RearStiff_2000_58000", comparison.CandidateLabel);
            Assert.NotEmpty(comparison.Deltas);

            string[] expectedMetrics =
            {
                "PeakSpeedKph",
                "PeakAccelerationG",
                "PeakBrakingDecelerationG",
                "PeakAbsLateralG",
                "PeakAbsYawRateDegPerSec",
                "FrontBrakeLockSampleCount",
                "RearBrakeLockSampleCount",
                "RearWheelspinSampleCount",
                "GearShiftCount",
                "PeakTireSurfaceTempCelsius",
                "PeakBrakeTempCelsius"
            };

            foreach (string metric in expectedMetrics)
            {
                StintComparisonDelta? delta = comparison.Deltas.FirstOrDefault(d => d.MetricName == metric);
                Assert.NotNull(delta);
                Assert.Equal(delta!.CandidateValue - delta.BaselineValue, delta.DeltaValue, precision: 6);
                Assert.False(string.IsNullOrWhiteSpace(delta.Interpretation));
                AssertNoForbiddenTokens(delta.Interpretation);
            }

            StintComparisonDelta yawDelta = comparison.Deltas.First(d => d.MetricName == "PeakAbsYawRateDegPerSec");
            Assert.True(yawDelta.DeltaValue > 50.0, $"Expected rear-stiff ARB to show large positive yaw delta vs front-stiff, got {yawDelta.DeltaValue:F2}");

            Assert.Contains("FrontStiff_58000_2000", comparison.MarkdownSummary, StringComparison.Ordinal);
            Assert.Contains("RearStiff_2000_58000", comparison.MarkdownSummary, StringComparison.Ordinal);
            Assert.Contains("PeakAbsYawRateDegPerSec", comparison.MarkdownSummary, StringComparison.Ordinal);
            Assert.Contains("Peak |Body Slip Angle|", comparison.MarkdownSummary, StringComparison.Ordinal);
            AssertNoForbiddenTokens(comparison.MarkdownSummary);
        }

        [Fact]
        public void HighThermalStint_EmitsRealTireAndCoolantThermalWarnings()
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            VehicleSimulation sim = CreateSettledSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var recorder = new TelemetryRecorder(120.0, 6);

            // Sustained low-speed brake-assisted burnout/donuts with nitrous to keep airflow low while generating high RPM and tire slip heat
            for (int i = 0; i < 120 * 24; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 1.0, brake: 0.25, steer: 0.90, nitrousPressed: true, requestElectronicAssists: false), Dt);
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim, new TelemetrySessionContext("diag-thm", "thermal-stress", "test_track"));
            Assert.True(bundle.Summary.PeakTireSurfaceTempCelsius >= 98.0,
                $"Expected tire overheat >= 98 C, got {bundle.Summary.PeakTireSurfaceTempCelsius:F1} C.");
            Assert.True(bundle.Summary.PeakCoolantTempCelsius >= 105.0,
                $"Expected coolant >= 105 C, got {bundle.Summary.PeakCoolantTempCelsius:F1} C.");

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            Assert.Contains(report.Findings, f => f.Subsystem == "ThermalAndWear" && f.Code == "THM-TIRE-OVERHEAT");
            Assert.Contains(report.Findings, f => f.Subsystem == "ThermalAndWear" && f.Code == "THM-COOLANT-HIGH");
        }

        [Fact]
        public void HighTireWearSummary_EmitsTireWearWarning()
        {
            PlayerObservableTelemetryBundle bundle = RunCorneringArbBundle(14500.0, 12500.0, "wear-stint");
            bundle.Summary.MaxTireWearPercent = 42.5;

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            Assert.Contains(report.Findings, f =>
                f.Subsystem == "ThermalAndWear" &&
                f.Code == "WRN-TIRE-WEAR" &&
                f.Severity == DiagnosticSeverity.Warning);
        }

        [Fact]
        public void SmoothBaselineStint_DoesNotEmitFalseWarningOrCriticalBalanceFindings()
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            VehicleSimulation sim = CreateSettledSim(setup, PhysicsProfilePresets.CreatePrototypeStreetAction());
            var recorder = new TelemetryRecorder(120.0, 4);

            // Smooth acceleration up to cruising corner speed, then gentle steady cornering and mild braking
            for (int i = 0; i < 360; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.65), Dt);
                recorder.ObserveStep(sim);
            }
            for (int i = 0; i < 300; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.32, steer: 0.25), Dt);
                recorder.ObserveStep(sim);
            }
            for (int i = 0; i < 180; i++)
            {
                sim.Step(new VehicleInputFrame(brake: 0.35), Dt);
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim, new TelemetrySessionContext("diag-nom", "nominal-smooth", "test_track"));
            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(bundle);
            AssertReportInvariantsAndNoSolverLeak(report);

            Assert.DoesNotContain(report.Findings, f => f.Severity >= DiagnosticSeverity.Warning);
        }

        [Fact]
        public void MinimalOrEmptyBundle_HandlesEdgeCaseSafelyWithUncertaintyNote()
        {
            ObservableSetupSnapshot setup = new ObservableSetupSnapshot(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup());
            ObservableSummaryMetrics summary = new ObservableSummaryMetrics();
            PlayerObservableTelemetryBundle emptyBundle = new PlayerObservableTelemetryBundle(
                vehicleId: "proto_coupe_rwd_30t",
                vehicleDisplayName: "Blacktop RS-30T Prototype Coupe",
                finalPhysicsProfileId: PhysicsProfilePresets.CompetitiveId,
                fixedSimulationRateHz: 120.0,
                sampleIntervalTicks: 6,
                totalElapsedSeconds: 0.0,
                totalDistanceMeters: 0.0,
                setup: setup,
                summary: summary,
                samples: Array.Empty<ObservableTelemetrySample>());

            NpcEngineerDiagnosisReport report = NpcEngineerDiagnosticEngine.Analyze(emptyBundle);
            AssertReportInvariantsAndNoSolverLeak(report);
            Assert.Equal(0, report.AnalyzedSampleCount);
            Assert.Contains(report.Findings, f => f.Code == "TEL-INSUFFICIENT-DATA");

            Assert.Throws<ArgumentNullException>(() => NpcEngineerDiagnosticEngine.Analyze(null!));
            Assert.Throws<ArgumentNullException>(() => StandardizedTelemetryReportBuilder.Compare(null!, emptyBundle));
            Assert.Throws<ArgumentNullException>(() => StandardizedTelemetryReportBuilder.Compare(emptyBundle, null!));
        }

        [Fact]
        public void DiagnosticsSourceFiles_NeverReferencePrivateSolverConstants()
        {
            string diagnosticsDir = Path.Combine(FindRepoRoot(), "core", "Runtime", "Diagnostics");
            string[] csFiles = Directory.GetFiles(diagnosticsDir, "*.cs", SearchOption.AllDirectories);
            Assert.True(csFiles.Length >= 2, "Expected at least NpcEngineerDiagnosticEngine and StandardizedTelemetryReportBuilder."); // R03 added DiagnosticsTierService.cs; every file is still token-scanned below

            foreach (string file in csFiles)
            {
                string source = File.ReadAllText(file);
                AssertNoForbiddenTokens(source);
            }
        }
    }
}
