using System;
using System.Globalization;
using System.IO;
using System.Text;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>
    /// 7-maneuver autonomous driving-feel benchmark suite comparing COMPETITIVE (Assetto/F1-oriented)
    /// and STREET_ACTION (Forza Horizon / GTA-oriented) against sports-coupe target envelopes.
    /// Exports a scorecard JSON to .dotnet-build/eval/benchmarks/benchmark_scorecard.json.
    /// </summary>
    public sealed class DrivingFeelBenchmarkTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static (VehicleSimulation sim, DriverInputConditioner cond) CreateSim(
            PhysicsProfile profile,
            SessionCapabilityFlags? flags = null)
        {
            var sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile,
                flags ?? SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
            var cond = new DriverInputConditioner();

            // Settle suspension on flat ground
            for (int i = 0; i < 120; i++)
                sim.Step(new VehicleInputFrame(brake: 0.6), Dt);

            return (sim, cond);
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

        private static (double t100, double t200, int maxGear, double peakSpeedKph) RunAccelBenchmark(PhysicsProfile profile)
        {
            var (sim, cond) = CreateSim(profile, SessionCapabilityFlags.IllegalRaceDirection);
            double t100 = -1.0;
            double t200 = -1.0;
            int maxGear = 1;
            double peakSpeed = 0.0;

            for (int tick = 0; tick < 2640; tick++) // 22 s
            {
                VehicleInputFrame input = cond.Condition(
                    rawThrottle: 1.0,
                    rawBrake: 0.0,
                    rawSteer: 0.0,
                    handbrake: 0.0,
                    manualShiftDelta: 0,
                    autoShiftAssist: true,
                    nitrousPressed: false,
                    requestElectronicAssists: true,
                    sim.Spec,
                    sim.ActiveProfile,
                    sim.CurrentState,
                    Dt);

                VehiclePhysicalState s = sim.Step(input, Dt);
                double t = (tick + 1) * Dt;
                if (t100 < 0.0 && s.SpeedKph >= 100.0) t100 = t;
                if (t200 < 0.0 && s.SpeedKph >= 200.0) t200 = t;
                if (s.Powertrain.CurrentGear > maxGear) maxGear = s.Powertrain.CurrentGear;
                if (s.SpeedKph > peakSpeed) peakSpeed = s.SpeedKph;
            }

            return (t100, t200, maxGear, peakSpeed);
        }

        private static (double distMeters, double peakDecelG, double yawDeltaDeg) RunBraking100To0Benchmark(PhysicsProfile profile)
        {
            var (sim, cond) = CreateSim(profile);

            // Accelerate to >= 102 km/h
            for (int i = 0; i < 960; i++)
            {
                VehicleInputFrame accel = cond.Condition(1.0, 0.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(accel, Dt);
                if (s.SpeedKph >= 102.0) break;
            }

            // Coast slightly until ~100 km/h
            while (sim.CurrentState.SpeedKph > 100.2)
            {
                VehicleInputFrame coast = cond.Condition(0.0, 0.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                sim.Step(coast, Dt);
            }

            double startDist = sim.CurrentState.CumulativeDistanceMeters;
            double startYaw = sim.CurrentState.Orientation.YawDegrees;
            double peakDecelG = 0.0;

            for (int i = 0; i < 600; i++) // up to 5 s
            {
                VehicleInputFrame brake = cond.Condition(0.0, 1.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(brake, Dt);
                if (-s.LongitudinalG > peakDecelG) peakDecelG = -s.LongitudinalG;
                if (s.SpeedKph < 1.0) break;
            }

            double stopDist = sim.CurrentState.CumulativeDistanceMeters - startDist;
            double yawDelta = System.Math.Abs(sim.CurrentState.Orientation.YawDegrees - startYaw);
            return (stopDist, peakDecelG, yawDelta);
        }

        private static (double sustainedLatG, double peakYawRateDeg) RunSkidpadAndStepSteer(PhysicsProfile profile, out double riseTime90Sec)
        {
            var (sim, cond) = CreateSim(profile);

            // Build speed to ~98 km/h
            for (int i = 0; i < 720; i++)
            {
                VehicleInputFrame accel = cond.Condition(1.0, 0.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(accel, Dt);
                if (s.SpeedKph >= 98.0) break;
            }

            const int stepTicks = 360; // 3 s steady full-steer turn
            double[] yawHistory = new double[stepTicks];
            double sumLatG = 0.0;
            int latSamples = 0;
            double peakYaw = 0.0;

            for (int i = 0; i < stepTicks; i++)
            {
                VehicleInputFrame turn = cond.Condition(0.45, 0.0, 1.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(turn, Dt);
                yawHistory[i] = s.YawRateDegPerSec;
                if (System.Math.Abs(s.YawRateDegPerSec) > peakYaw) peakYaw = System.Math.Abs(s.YawRateDegPerSec);
                if (i >= 120) // steady-state window 1s..3s
                {
                    sumLatG += System.Math.Abs(s.LateralG);
                    latSamples++;
                }
            }

            double steadyYaw = 0.0;
            for (int i = 240; i < stepTicks; i++) steadyYaw += yawHistory[i];
            steadyYaw /= (stepTicks - 240);

            riseTime90Sec = stepTicks * Dt;
            double target90 = System.Math.Abs(steadyYaw) * 0.90;
            for (int i = 0; i < stepTicks; i++)
            {
                if (System.Math.Abs(yawHistory[i]) >= target90)
                {
                    riseTime90Sec = (i + 1) * Dt;
                    break;
                }
            }

            return (sumLatG / System.Math.Max(1, latSamples), peakYaw);
        }

        private static (double peakPosYaw, double peakNegYaw, double maxSideslipDeg) RunSlalomBenchmark(PhysicsProfile profile)
        {
            var (sim, cond) = CreateSim(profile);

            for (int i = 0; i < 720; i++)
            {
                VehicleInputFrame accel = cond.Condition(1.0, 0.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                if (sim.Step(accel, Dt).SpeedKph >= 100.0) break;
            }

            double peakPosYaw = 0.0;
            double peakNegYaw = 0.0;
            double maxBeta = 0.0;

            for (int i = 0; i < 480; i++) // 4 s L -> R -> L slalom
            {
                double steer = i < 120 ? -0.75 : (i < 300 ? 0.75 : -0.75);
                VehicleInputFrame input = cond.Condition(0.45, 0.0, steer, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(input, Dt);

                if (s.YawRateDegPerSec > peakPosYaw) peakPosYaw = s.YawRateDegPerSec;
                if (s.YawRateDegPerSec < peakNegYaw) peakNegYaw = s.YawRateDegPerSec;
                if (s.ForwardSpeedMps > 5.0)
                {
                    double beta = System.Math.Abs(System.Math.Atan2(s.LateralSpeedMps, s.ForwardSpeedMps) * MathUtil.Rad2Deg);
                    if (beta > maxBeta) maxBeta = beta;
                }
            }

            return (peakPosYaw, peakNegYaw, maxBeta);
        }

        private static (double peakBetaDeg, double settledBetaDeg, double finalYawRateDeg) RunDriftAndRecoveryBenchmark(PhysicsProfile profile)
        {
            var (sim, cond) = CreateSim(profile);

            for (int i = 0; i < 720; i++)
            {
                VehicleInputFrame accel = cond.Condition(1.0, 0.0, 0.0, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                if (sim.Step(accel, Dt).SpeedKph >= 92.0) break;
            }

            double peakBeta = 0.0;
            // 0.45s handbrake drift initiation + 0.6s power slide, then 2.5s straight recovery
            for (int i = 0; i < 420; i++)
            {
                bool hbPhase = i < 54;
                bool slidePhase = i < 126;
                double steer = slidePhase ? 0.85 : 0.0;
                double throttle = hbPhase ? 0.40 : (slidePhase ? 0.85 : 0.35);
                double hb = hbPhase ? 1.0 : 0.0;

                VehicleInputFrame input = cond.Condition(throttle, 0.0, steer, hb, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt);
                VehiclePhysicalState s = sim.Step(input, Dt);
                if (s.ForwardSpeedMps > 3.0)
                {
                    double beta = System.Math.Abs(System.Math.Atan2(s.LateralSpeedMps, s.ForwardSpeedMps) * MathUtil.Rad2Deg);
                    if (beta > peakBeta) peakBeta = beta;
                }
            }

            VehiclePhysicalState finalState = sim.CurrentState;
            double settledBeta = finalState.ForwardSpeedMps > 2.0
                ? System.Math.Abs(System.Math.Atan2(finalState.LateralSpeedMps, finalState.ForwardSpeedMps) * MathUtil.Rad2Deg)
                : 0.0;
            return (peakBeta, settledBeta, finalState.YawRateDegPerSec);
        }

        [Fact]
        public void SevenManeuverDrivingFeelBenchmarks_MeetTargetSportsCoupeEnvelopesAndExportScorecard()
        {
            PhysicsProfile comp = PhysicsProfilePresets.CreatePrototypeCompetitive();
            PhysicsProfile street = PhysicsProfilePresets.CreatePrototypeStreetAction();

            // 1. 0-100 & 0-200 Acceleration
            var accelStreet = RunAccelBenchmark(street);
            var accelComp = RunAccelBenchmark(comp);
            Assert.InRange(accelStreet.t100, 3.6, 5.2);
            Assert.InRange(accelStreet.t200, 11.5, 19.5);
            Assert.True(accelStreet.maxGear >= 4, $"Expected >= 4th gear, got {accelStreet.maxGear}");
            Assert.InRange(accelComp.t100, 3.8, 5.5);

            // 2. 100-0 Braking Distance
            var brakeStreet = RunBraking100To0Benchmark(street);
            var brakeComp = RunBraking100To0Benchmark(comp);
            Assert.InRange(brakeStreet.distMeters, 26.0, 42.0);
            Assert.True(brakeStreet.peakDecelG >= 0.95, $"Expected STREET braking >= 0.95G, got {brakeStreet.peakDecelG:F2}G");
            Assert.True(brakeStreet.yawDeltaDeg < 8.0, $"Expected straight braking stability, got {brakeStreet.yawDeltaDeg:F2} deg");
            Assert.InRange(brakeComp.distMeters, 26.0, 45.0);

            // 3 & 4. Skidpad Lateral G + Step-Steer Yaw Response
            var skidComp = RunSkidpadAndStepSteer(comp, out double riseCompSec);
            var skidStreet = RunSkidpadAndStepSteer(street, out double riseStreetSec);
            Assert.InRange(skidComp.sustainedLatG, 0.95, 1.35);
            Assert.InRange(skidStreet.sustainedLatG, 1.15, 1.55);
            Assert.True(skidStreet.sustainedLatG > skidComp.sustainedLatG,
                $"Expected STREET_ACTION skidpad ({skidStreet.sustainedLatG:F2}G) > COMPETITIVE ({skidComp.sustainedLatG:F2}G).");
            Assert.InRange(riseStreetSec, 0.07, 0.45);
            Assert.InRange(riseCompSec, 0.07, 0.50);
            Assert.True(skidStreet.peakYawRateDeg < 75.0, $"Expected controlled yaw rate, got {skidStreet.peakYawRateDeg:F1} deg/s");

            // 5. 100 km/h Slalom Agility
            var slalomStreet = RunSlalomBenchmark(street);
            Assert.True(slalomStreet.peakPosYaw > 15.0 && slalomStreet.peakNegYaw < -15.0,
                $"Expected crisp slalom yaw reversals, got +{slalomStreet.peakPosYaw:F1} / {slalomStreet.peakNegYaw:F1} deg/s");
            Assert.True(slalomStreet.maxSideslipDeg < 30.0,
                $"Expected STREET_ACTION slalom without spinout, got {slalomStreet.maxSideslipDeg:F1} deg");

            // 6. STREET_ACTION Handbrake Drift & Self-Aligning Recovery
            var driftStreet = RunDriftAndRecoveryBenchmark(street);
            Assert.InRange(driftStreet.peakBetaDeg, 8.0, 42.0);
            Assert.True(driftStreet.settledBetaDeg < 10.0,
                $"Expected drift self-aligning recovery < 10 deg, got {driftStreet.settledBetaDeg:F2} deg");
            Assert.True(System.Math.Abs(driftStreet.finalYawRateDeg) < 20.0,
                $"Expected yaw rate settled after drift, got {driftStreet.finalYawRateDeg:F2} deg/s");

            // 7. AI-01 Privacy & Benchmark Scorecard Export
            var (sim, cond) = CreateSim(street);
            var rec = new TelemetryRecorder(120.0, 6);
            for (int t = 0; t < 240; t++)
            {
                sim.Step(cond.Condition(0.9, 0.0, 0.25, 0.0, 0, true, false, true, sim.Spec, sim.ActiveProfile, sim.CurrentState, Dt), Dt);
                rec.ObserveStep(sim);
            }
            string json = TelemetryJsonExporter.ToJson(rec.BuildBundle(sim));
            Assert.DoesNotContain("optimalSlipSteerLimitGain", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("selfAligningCountersteerGain", json, StringComparison.OrdinalIgnoreCase);

            // Persist scorecard JSON for orchestrator inspection
            string benchDir = Path.Combine(FindRepoRoot(), ".dotnet-build", "eval", "benchmarks");
            Directory.CreateDirectory(benchDir);
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendFormat(inv, "  \"streetAction_0to100_s\": {0:F2},\n", accelStreet.t100);
            sb.AppendFormat(inv, "  \"streetAction_0to200_s\": {0:F2},\n", accelStreet.t200);
            sb.AppendFormat(inv, "  \"competitive_0to100_s\": {0:F2},\n", accelComp.t100);
            sb.AppendFormat(inv, "  \"streetAction_100to0_m\": {0:F2},\n", brakeStreet.distMeters);
            sb.AppendFormat(inv, "  \"streetAction_peakBrakeG\": {0:F2},\n", brakeStreet.peakDecelG);
            sb.AppendFormat(inv, "  \"competitive_100to0_m\": {0:F2},\n", brakeComp.distMeters);
            sb.AppendFormat(inv, "  \"competitive_skidpadLatG\": {0:F2},\n", skidComp.sustainedLatG);
            sb.AppendFormat(inv, "  \"streetAction_skidpadLatG\": {0:F2},\n", skidStreet.sustainedLatG);
            sb.AppendFormat(inv, "  \"streetAction_stepSteerRise90_s\": {0:F2},\n", riseStreetSec);
            sb.AppendFormat(inv, "  \"competitive_stepSteerRise90_s\": {0:F2},\n", riseCompSec);
            sb.AppendFormat(inv, "  \"streetAction_slalomPosYawDegPerSec\": {0:F1},\n", slalomStreet.peakPosYaw);
            sb.AppendFormat(inv, "  \"streetAction_slalomNegYawDegPerSec\": {0:F1},\n", slalomStreet.peakNegYaw);
            sb.AppendFormat(inv, "  \"streetAction_slalomMaxBetaDeg\": {0:F1},\n", slalomStreet.maxSideslipDeg);
            sb.AppendFormat(inv, "  \"streetAction_driftPeakBetaDeg\": {0:F1},\n", driftStreet.peakBetaDeg);
            sb.AppendFormat(inv, "  \"streetAction_driftSettledBetaDeg\": {0:F2}\n", driftStreet.settledBetaDeg);
            sb.AppendLine("}");
            File.WriteAllText(Path.Combine(benchDir, "benchmark_scorecard.json"), sb.ToString());
        }
    }
}
