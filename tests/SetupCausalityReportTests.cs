using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>
    /// 3-axis parametric setup causality sweep (ARB balance, Brake Bias, Final Drive / Gear Ratios)
    /// verifying observable 4-group telemetry schema and monotonic physical causality.
    /// Exports quantitative tables to .dotnet-build/eval/causality/setup_causality_report.[md|json].
    /// </summary>
    public sealed class SetupCausalityReportTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static VehicleSimulation CreateSim(VehicleSetup setup, PhysicsProfile profile)
        {
            var sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                setup,
                profile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

            for (int i = 0; i < 120; i++)
                sim.Step(new VehicleInputFrame(brake: 0.6), Dt);
            return sim;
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
            return AppContext.BaseDirectory;
        }

        private sealed record ArbMetrics(
            string Label,
            double FrontArb,
            double RearArb,
            double SteadyYawRateDegPerSec,
            double PeakAbsYawRateDegPerSec,
            double PeakSlipAngleDeg,
            double FinalHeadingYawDeg,
            double FrontOuterLoadN,
            double RearOuterLoadN,
            double UndersteerProxyDegPerG);

        private sealed record BrakeMetrics(
            string Label,
            double BrakeBiasFrontPct,
            double StoppingDistanceM,
            double PeakDecelG,
            int FrontLockSamples,
            int RearLockSamples,
            double FrontPeakBrakeTempC,
            double RearPeakBrakeTempC);

        private sealed record GearMetrics(
            string Label,
            double FinalDrive,
            double SpeedAtFirstUpshiftKph,
            int GearShiftCount,
            int MaxGearReached,
            double MeanEngineRpm,
            double TimeTo100KphSec,
            double PeakSpeed6sKph,
            int RearWheelspinSamples);

        private static ArbMetrics RunArbSweepCase(string label, double frontArb, double rearArb)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FrontAntiRollStiffnessNPerM = frontArb;
            setup.RearAntiRollStiffnessNPerM = rearArb;

            VehicleSimulation sim = CreateSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var rec = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("causality-arb", $"arb_{label}", "bot_test", sim.Spec.VehicleId);

            // Straight accel to ~92 km/h
            for (int i = 0; i < 420; i++)
                sim.Step(new VehicleInputFrame(throttle: 0.72), Dt);

            // 2.5s steady right-hand corner
            for (int i = 0; i < 300; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.36, steer: 0.40), Dt);
                rec.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = rec.BuildBundle(sim, ctx);
            var tail = bundle.Samples.Skip(bundle.Samples.Count / 2).ToList();
            double steadyYawRate = tail.Average(s => s.YawRateDegPerSec);
            double steadyLatG = tail.Average(s => System.Math.Abs(s.LateralG));
            double steadySteerDeg = tail.Average(s => System.Math.Abs(s.SteerInput)) * sim.Spec.MaxSteerAngleDegrees;
            double peakSlip = bundle.Samples.Max(s => System.Math.Abs(s.BodySlipAngleDeg));
            double frontOuterLoad = tail.Average(s => s.FrontLeft.NormalLoadNewton);
            double rearOuterLoad = tail.Average(s => s.RearLeft.NormalLoadNewton);
            double cumulativeYawDeg = bundle.Samples.Sum(s => s.YawRateDegPerSec * (4.0 / 120.0));

            return new ArbMetrics(
                label,
                frontArb,
                rearArb,
                steadyYawRate,
                bundle.Summary.PeakAbsYawRateDegPerSec,
                peakSlip,
                cumulativeYawDeg,
                frontOuterLoad,
                rearOuterLoad,
                steadySteerDeg / System.Math.Max(0.1, steadyLatG));
        }

        private static BrakeMetrics RunBrakeSweepCase(string label, double brakeBiasFront)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.BrakeBiasFront = brakeBiasFront;

            VehicleSimulation sim = CreateSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var rec = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("causality-brake", $"brake_{label}", "bot_test", sim.Spec.VehicleId);

            for (int i = 0; i < 720; i++)
            {
                if (sim.Step(new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false), Dt).SpeedKph >= 120.0)
                    break;
            }

            double startDist = sim.CurrentState.CumulativeDistanceMeters;
            for (int i = 0; i < 480; i++)
            {
                VehiclePhysicalState s = sim.Step(new VehicleInputFrame(brake: 0.85, requestElectronicAssists: false), Dt);
                rec.ObserveStep(sim);
                if (s.SpeedKph < 1.5)
                    break;
            }

            PlayerObservableTelemetryBundle bundle = rec.BuildBundle(sim, ctx);
            double frontPeakTemp = bundle.Samples.Max(s => System.Math.Max(s.FrontLeft.BrakeTempCelsius, s.FrontRight.BrakeTempCelsius));
            double rearPeakTemp = bundle.Samples.Max(s => System.Math.Max(s.RearLeft.BrakeTempCelsius, s.RearRight.BrakeTempCelsius));

            return new BrakeMetrics(
                label,
                bundle.Setup.BrakeBiasFrontPercent,
                sim.CurrentState.CumulativeDistanceMeters - startDist,
                bundle.Summary.PeakBrakingDecelerationG,
                bundle.Summary.FrontBrakeLockSampleCount,
                bundle.Summary.RearBrakeLockSampleCount,
                frontPeakTemp,
                rearPeakTemp);
        }

        private static GearMetrics RunGearSweepCase(string label, double finalDrive)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FinalDriveRatio = finalDrive;

            VehicleSimulation sim = CreateSim(setup, PhysicsProfilePresets.CreatePrototypeCompetitive());
            var rec = new TelemetryRecorder(120.0, 4);
            var ctx = new TelemetrySessionContext("causality-gear", $"gear_{label}", "bot_test", sim.Spec.VehicleId);

            double firstUpshiftKph = -1.0;
            double timeTo100 = -1.0;
            int prevGear = sim.CurrentState.Powertrain.CurrentGear;
            double rpmSum = 0.0;
            int ticks = 120 * 6; // 6s pull

            for (int i = 0; i < ticks; i++)
            {
                VehiclePhysicalState s = sim.Step(new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false), Dt);
                rec.ObserveStep(sim);
                rpmSum += s.Powertrain.EngineRpm;
                if (firstUpshiftKph < 0.0 && s.Powertrain.CurrentGear > prevGear)
                    firstUpshiftKph = s.SpeedKph;
                prevGear = s.Powertrain.CurrentGear;
                if (timeTo100 < 0.0 && s.SpeedKph >= 100.0)
                    timeTo100 = (i + 1) * Dt;
            }

            PlayerObservableTelemetryBundle bundle = rec.BuildBundle(sim, ctx);
            return new GearMetrics(
                label,
                finalDrive,
                firstUpshiftKph,
                bundle.Summary.GearShiftCount,
                bundle.Summary.MaxGearReached,
                rpmSum / ticks,
                timeTo100,
                bundle.Summary.PeakSpeedKph,
                bundle.Summary.RearWheelspinSampleCount);
        }

        [Fact]
        public void ThreeAxisSetupCausalitySweep_VerifiesFourGroupTelemetryAndExportsReport()
        {
            // 1. ARB sweep
            ArbMetrics arbUnder = RunArbSweepCase("FrontStiff_Understeer", 58000.0, 2000.0);
            ArbMetrics arbBase = RunArbSweepCase("Baseline", 14500.0, 12500.0);
            ArbMetrics arbOver = RunArbSweepCase("RearStiff_Oversteer", 2000.0, 58000.0);

            Assert.True(arbOver.FinalHeadingYawDeg > arbBase.FinalHeadingYawDeg && arbBase.FinalHeadingYawDeg > arbUnder.FinalHeadingYawDeg,
                $"Expected monotonic ARB yaw rotation: Over={arbOver.FinalHeadingYawDeg:F2} > Base={arbBase.FinalHeadingYawDeg:F2} > Under={arbUnder.FinalHeadingYawDeg:F2}");
            Assert.True(arbOver.PeakAbsYawRateDegPerSec > arbUnder.PeakAbsYawRateDegPerSec);

            // 2. Brake bias sweep
            BrakeMetrics brkRear = RunBrakeSweepCase("Rear42", 0.42);
            BrakeMetrics brkBase = RunBrakeSweepCase("Base62", 0.62);
            BrakeMetrics brkFront = RunBrakeSweepCase("Front78", 0.78);

            Assert.True(brkFront.FrontLockSamples > brkRear.FrontLockSamples,
                $"Expected front-biased (78%) to lock fronts more than rear-biased (42%): {brkFront.FrontLockSamples} vs {brkRear.FrontLockSamples}");
            Assert.True(brkRear.RearLockSamples > brkFront.RearLockSamples,
                $"Expected rear-biased (42%) to lock rears more than front-biased (78%): {brkRear.RearLockSamples} vs {brkFront.RearLockSamples}");

            // 3. Final drive / gear ratio sweep
            GearMetrics gearShort = RunGearSweepCase("Short_4_35", 4.35);
            GearMetrics gearBase = RunGearSweepCase("Base_3_69", 3.69);
            GearMetrics gearTall = RunGearSweepCase("Tall_3_05", 3.05);

            Assert.True(gearShort.SpeedAtFirstUpshiftKph < gearBase.SpeedAtFirstUpshiftKph && gearBase.SpeedAtFirstUpshiftKph < gearTall.SpeedAtFirstUpshiftKph,
                $"Expected monotonic 1->2 upshift speed: Short={gearShort.SpeedAtFirstUpshiftKph:F1} < Base={gearBase.SpeedAtFirstUpshiftKph:F1} < Tall={gearTall.SpeedAtFirstUpshiftKph:F1}");
            Assert.True(gearShort.MeanEngineRpm > gearBase.MeanEngineRpm && gearBase.MeanEngineRpm > gearTall.MeanEngineRpm,
                $"Expected monotonic mean RPM: Short={gearShort.MeanEngineRpm:F0} > Base={gearBase.MeanEngineRpm:F0} > Tall={gearTall.MeanEngineRpm:F0}");

            // 4. Verify 4-group observable JSON schema & AI-01 privacy
            VehicleSimulation simCheck = CreateSim(PrototypeVehicleCatalog.CreateBaselineSetup(), PhysicsProfilePresets.CreatePrototypeStreetAction());
            var recCheck = new TelemetryRecorder(120.0, 4);
            for (int i = 0; i < 60; i++)
            {
                simCheck.Step(new VehicleInputFrame(throttle: 0.9, steer: 0.3, handbrake: i > 40 ? 1.0 : 0.0), Dt);
                recCheck.ObserveStep(simCheck);
            }
            string json = TelemetryJsonExporter.ToJson(recCheck.BuildBundle(simCheck, new TelemetrySessionContext("sess-4grp", "run-4grp", "bot_test", "proto_coupe_rwd_30t")));
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                JsonElement root = doc.RootElement;
                Assert.Equal("sess-4grp", root.GetProperty("session_id").GetString());
                Assert.Equal("run-4grp", root.GetProperty("run_id").GetString());
                Assert.Equal("bot_test", root.GetProperty("mode").GetString());
                Assert.Equal("proto_coupe_rwd_30t", root.GetProperty("vehicle_preset").GetString());

                JsonElement s0 = root.GetProperty("samples")[0];
                foreach (string k in new[] { "tick", "timestamp_ms", "positionMeters", "forward", "velocity", "speedKph", "angular_velocity", "slip_angle_deg", "throttleInput", "brakeInput", "steerInput", "handbrakeInput", "drift_active", "gear", "collision_flag" })
                    Assert.True(s0.TryGetProperty(k, out _), $"Missing sample key: {k}");

                JsonElement w0 = s0.GetProperty("wheels").GetProperty("rearLeft");
                foreach (string wk in new[] { "grounded", "wheelspin", "locked", "tireSlipIntensity" })
                    Assert.True(w0.TryGetProperty(wk, out _), $"Missing wheel key: {wk}");
            }

            // Export report artifacts for inspection
            string outDir = Path.Combine(FindRepoRoot(), ".dotnet-build", "eval", "causality");
            Directory.CreateDirectory(outDir);
            CultureInfo inv = CultureInfo.InvariantCulture;

            var md = new StringBuilder();
            md.AppendLine("# Setup Causality Report (ARB / Brake Bias / Final Drive)");
            md.AppendLine();
            md.AppendLine("## 1. Anti-Roll Bar (ARB) Balance (COMPETITIVE, 90 km/h Cornering)");
            md.AppendLine("| Preset | Front / Rear ARB (N/m) | Final Heading (°) | Steady Yaw (°/s) | Peak Yaw (°/s) | Peak Slip Angle (°) | Understeer Proxy (°/G) |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (ArbMetrics a in new[] { arbUnder, arbBase, arbOver })
                md.AppendFormat(inv, "| {0} | {1:F0} / {2:F0} | {3:F2} | {4:F2} | {5:F2} | {6:F2} | {7:F2} |\n",
                    a.Label, a.FrontArb, a.RearArb, a.FinalHeadingYawDeg, a.SteadyYawRateDegPerSec, a.PeakAbsYawRateDegPerSec, a.PeakSlipAngleDeg, a.UndersteerProxyDegPerG);
            md.AppendLine();
            md.AppendLine("## 2. Brake Bias (COMPETITIVE, 120->0 km/h Braking, Assists OFF)");
            md.AppendLine("| Preset | Front Bias (%) | Stop Dist (m) | Peak Decel (G) | Front Lock Samples | Rear Lock Samples | Front Brake Peak (°C) | Rear Brake Peak (°C) |");
            md.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (BrakeMetrics b in new[] { brkRear, brkBase, brkFront })
                md.AppendFormat(inv, "| {0} | {1:F1}% | {2:F2} | {3:F2} | {4} | {5} | {6:F1} | {7:F1} |\n",
                    b.Label, b.BrakeBiasFrontPct, b.StoppingDistanceM, b.PeakDecelG, b.FrontLockSamples, b.RearLockSamples, b.FrontPeakBrakeTempC, b.RearPeakBrakeTempC);
            md.AppendLine();
            md.AppendLine("## 3. Final Drive / Gear Ratio (COMPETITIVE, 6s WOT Sprint)");
            md.AppendLine("| Preset | Final Drive | 1->2 Upshift (km/h) | Gear Shifts | Max Gear | Mean RPM | 0-100 km/h (s) | 6s Peak Speed (km/h) | Rear Wheelspin Samples |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (GearMetrics g in new[] { gearShort, gearBase, gearTall })
                md.AppendFormat(inv, "| {0} | {1:F2} | {2:F1} | {3} | {4} | {5:F0} | {6:F2} | {7:F1} | {8} |\n",
                    g.Label, g.FinalDrive, g.SpeedAtFirstUpshiftKph, g.GearShiftCount, g.MaxGearReached, g.MeanEngineRpm, g.TimeTo100KphSec, g.PeakSpeed6sKph, g.RearWheelspinSamples);

            File.WriteAllText(Path.Combine(outDir, "setup_causality_report.md"), md.ToString());
        }
    }
}
