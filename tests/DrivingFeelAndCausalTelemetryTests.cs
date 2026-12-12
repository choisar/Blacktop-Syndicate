using System;
using System.Text.Json;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class DrivingFeelAndCausalTelemetryTests
    {
        private static VehicleSimulation CreateSimulation(PhysicsProfile profile, VehicleSetup? setup = null)
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                setup ?? PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        private static void Settle(VehicleSimulation sim, TelemetryRecorder? recorder = null)
        {
            VehicleInputFrame parked = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 240; i++)
            {
                sim.Step(parked);
                recorder?.ObserveStep(sim);
            }
        }

        private static JsonElement Parse(string json, out JsonDocument doc)
        {
            doc = JsonDocument.Parse(json);
            return doc.RootElement;
        }

        // ------------------------------------------------------------------------------------------------
        // 1. Gearbox
        // ------------------------------------------------------------------------------------------------
        [Fact]
        public void GearProgressionAndSportDownshift_UpdatesGearRpmAndShiftCounterCausally()
        {
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive());
            Settle(sim);

            Assert.Equal(1, sim.CurrentState.Powertrain.CurrentGear);
            int startCounter = sim.CurrentState.Powertrain.ShiftEventCounter;

            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            int maxGear = 1;
            bool rpmDroppedAfterUpshift = false;
            int prevGear = sim.CurrentState.Powertrain.CurrentGear;
            double prevRpm = sim.CurrentState.Powertrain.EngineRpm;

            for (int tick = 0; tick < 120 * 16; tick++)
            {
                sim.Step(wot);
                PowertrainState pt = sim.CurrentState.Powertrain;
                if (pt.CurrentGear > prevGear)
                {
                    Assert.Equal(1, pt.LastShiftDirection);
                    // RPM must fall on an upshift relative to the pre-shift value (longer ratio).
                    double rpmAfter = pt.EngineRpm;
                    for (int k = 0; k < 30; k++)
                        sim.Step(wot);
                    if (sim.CurrentState.Powertrain.EngineRpm < prevRpm - 300.0)
                        rpmDroppedAfterUpshift = true;
                    prevGear = sim.CurrentState.Powertrain.CurrentGear;
                    prevRpm = sim.CurrentState.Powertrain.EngineRpm;
                    _ = rpmAfter;
                }
                else
                {
                    prevGear = pt.CurrentGear;
                    prevRpm = pt.EngineRpm;
                }
                maxGear = System.Math.Max(maxGear, sim.CurrentState.Powertrain.CurrentGear);
            }

            PowertrainState afterAccel = sim.CurrentState.Powertrain;
            Assert.True(afterAccel.ShiftEventCounter - startCounter >= 2,
                $"Expected >=2 shift events, got {afterAccel.ShiftEventCounter - startCounter}.");
            Assert.True(maxGear >= 3, $"Expected to reach gear >=3, reached {maxGear}.");
            Assert.True(rpmDroppedAfterUpshift, "Expected engine RPM to fall after an upshift.");
            Assert.True(sim.CurrentState.SpeedKph > 80.0);

            int gearBeforeBrake = afterAccel.CurrentGear;
            int counterBeforeBrake = afterAccel.ShiftEventCounter;
            bool sawDownshift = false;
            int lowestGear = gearBeforeBrake;
            VehicleInputFrame hardBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);
            for (int tick = 0; tick < 120 * 6 && sim.CurrentState.SpeedKph > 8.0; tick++)
            {
                sim.Step(hardBrake);
                PowertrainState pt = sim.CurrentState.Powertrain;
                if (pt.LastShiftDirection == -1 && pt.ShiftEventCounter > counterBeforeBrake)
                    sawDownshift = true;
                lowestGear = System.Math.Min(lowestGear, pt.CurrentGear);
            }

            Assert.True(sawDownshift, "Expected a downshift (LastShiftDirection == -1) during hard braking.");
            Assert.True(lowestGear < gearBeforeBrake, $"Gear should drop under braking ({gearBeforeBrake} -> {lowestGear}).");
        }

        // ------------------------------------------------------------------------------------------------
        // 2. Engine load + tire slip
        // ------------------------------------------------------------------------------------------------
        [Fact]
        public void EngineLoadAndTireFrictionSlipState_RespondCausallyToLaunchCruiseAndHandbrakeSlide()
        {
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeStreetAction());
            Settle(sim);

            Assert.True(sim.CurrentState.MaxTireSlipIntensity < 0.1,
                $"Parked slip intensity should be ~0, got {sim.CurrentState.MaxTireSlipIntensity:F3}");
            Assert.True(sim.CurrentState.Powertrain.EngineLoadNormalized < 0.2,
                $"Parked engine load should be low, got {sim.CurrentState.Powertrain.EngineLoadNormalized:F3}");

            double peakSlip = 0.0;
            double peakLoad = 0.0;
            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 120 * 5; i++)
            {
                sim.Step(wot);
                peakSlip = System.Math.Max(peakSlip, sim.CurrentState.MaxTireSlipIntensity);
                peakLoad = System.Math.Max(peakLoad, sim.CurrentState.Powertrain.EngineLoadNormalized);
            }

            // Handbrake turn at speed.
            double slideSlip = 0.0;
            VehicleInputFrame slide = new VehicleInputFrame(throttle: 0.8, steer: 0.7, handbrake: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 120 * 2; i++)
            {
                sim.Step(slide);
                slideSlip = System.Math.Max(slideSlip, sim.CurrentState.MaxTireSlipIntensity);
            }
            peakSlip = System.Math.Max(peakSlip, slideSlip);

            Assert.True(peakSlip > 0.45, $"Expected launch/handbrake slide to exceed slip intensity 0.45, got {peakSlip:F3}");
            Assert.True(slideSlip > 0.45, $"Handbrake slide alone should exceed slip intensity 0.45, got {slideSlip:F3}");
            Assert.True(peakLoad > 0.65, $"Expected WOT engine load > 0.65, got {peakLoad:F3}");

            // Coast: lift everything, slip and load should fall well below their peaks.
            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 120 * 4; i++)
                sim.Step(coast);

            Assert.True(sim.CurrentState.MaxTireSlipIntensity < peakSlip * 0.5,
                $"Coasting slip {sim.CurrentState.MaxTireSlipIntensity:F3} should be well below peak {peakSlip:F3}.");
            Assert.True(sim.CurrentState.Powertrain.EngineLoadNormalized < peakLoad * 0.5,
                $"Coasting load {sim.CurrentState.Powertrain.EngineLoadNormalized:F3} should be well below peak {peakLoad:F3}.");
        }

        // ------------------------------------------------------------------------------------------------
        // 3. Brake bias
        // ------------------------------------------------------------------------------------------------
        private sealed record BrakeRun(string Json, string Markdown, int FrontLocks, int RearLocks, double PeakDecelG);

        private static BrakeRun RunBrakeBias(double bias)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.BrakeBiasFront = bias;
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive(), setup);
            TelemetryRecorder recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 2);

            Settle(sim, recorder);
            VehicleInputFrame launch = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 120 * 40 && sim.CurrentState.SpeedKph < 120.0; i++)
            {
                sim.Step(launch);
                recorder.ObserveStep(sim);
            }

            VehicleInputFrame brake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 120 * 4; i++)
            {
                sim.Step(brake);
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            return new BrakeRun(
                TelemetryJsonExporter.ToJson(bundle),
                TelemetryMarkdownExporter.ToMarkdown(bundle),
                bundle.Summary.FrontBrakeLockSampleCount,
                bundle.Summary.RearBrakeLockSampleCount,
                bundle.Summary.PeakBrakingDecelerationG);
        }

        [Fact]
        public void BrakeBiasSetupChange_ExportsSetupAndShiftsLockupTowardBiasedAxle()
        {
            BrakeRun frontBiased = RunBrakeBias(0.78);
            BrakeRun rearBiased = RunBrakeBias(0.38);

            using (JsonDocument _ = JsonDocument.Parse(frontBiased.Json))
            {
            }
            JsonElement fRoot = Parse(frontBiased.Json, out JsonDocument fDoc);
            JsonElement rRoot = Parse(rearBiased.Json, out JsonDocument rDoc);
            using (fDoc)
            using (rDoc)
            {
                Assert.Equal(78.0, fRoot.GetProperty("setup").GetProperty("brakeBiasFrontPercent").GetDouble(), 1);
                Assert.Equal(38.0, rRoot.GetProperty("setup").GetProperty("brakeBiasFrontPercent").GetDouble(), 1);
                Assert.Equal(frontBiased.FrontLocks, fRoot.GetProperty("summary").GetProperty("frontBrakeLockSampleCount").GetInt32());
                Assert.Equal(rearBiased.RearLocks, rRoot.GetProperty("summary").GetProperty("rearBrakeLockSampleCount").GetInt32());
            }

            Assert.Contains("78.0%", frontBiased.Markdown, StringComparison.Ordinal);
            Assert.Contains("38.0%", rearBiased.Markdown, StringComparison.Ordinal);

            Assert.True(frontBiased.FrontLocks >= rearBiased.FrontLocks,
                $"Front-biased setup front locks {frontBiased.FrontLocks} should be >= rear-biased {rearBiased.FrontLocks}.");
            Assert.True(rearBiased.RearLocks >= frontBiased.RearLocks,
                $"Rear-biased setup rear locks {rearBiased.RearLocks} should be >= front-biased {frontBiased.RearLocks}.");
            Assert.True(
                frontBiased.FrontLocks > rearBiased.FrontLocks || rearBiased.RearLocks > frontBiased.RearLocks,
                $"Brake bias must causally change lock-up (front-biased F/R {frontBiased.FrontLocks}/{frontBiased.RearLocks}, rear-biased F/R {rearBiased.FrontLocks}/{rearBiased.RearLocks}).");
        }

        // ------------------------------------------------------------------------------------------------
        // 4. Final drive
        // ------------------------------------------------------------------------------------------------
        private sealed record PullRun(string Json, string Markdown, double SpeedAt2s, double PeakRpm, int Shifts, double MeanRpm);

        private static PullRun RunPull(double finalDrive)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FinalDriveRatio = finalDrive;
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive(), setup);
            TelemetryRecorder recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 2);
            Settle(sim, recorder);

            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            double speedAt2s = 0.0;
            double rpmSum = 0.0;
            int n = 0;
            for (int i = 0; i < 120 * 4; i++)
            {
                sim.Step(wot);
                recorder.ObserveStep(sim);
                rpmSum += sim.CurrentState.Powertrain.EngineRpm;
                n++;
                if (i == 120 * 2 - 1)
                    speedAt2s = sim.CurrentState.SpeedKph;
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            return new PullRun(
                TelemetryJsonExporter.ToJson(bundle),
                TelemetryMarkdownExporter.ToMarkdown(bundle),
                speedAt2s,
                bundle.Summary.PeakEngineRpm,
                bundle.Summary.GearShiftCount,
                rpmSum / n);
        }

        [Fact]
        public void FinalDriveSetupChange_ExportsSetupAndCausallyChangesShiftingRpmAndPull()
        {
            PullRun shortGear = RunPull(4.35);
            PullRun tallGear = RunPull(3.05);

            JsonElement sRoot = Parse(shortGear.Json, out JsonDocument sDoc);
            JsonElement tRoot = Parse(tallGear.Json, out JsonDocument tDoc);
            using (sDoc)
            using (tDoc)
            {
                Assert.Equal(4.35, sRoot.GetProperty("setup").GetProperty("finalDriveRatio").GetDouble(), 3);
                Assert.Equal(3.05, tRoot.GetProperty("setup").GetProperty("finalDriveRatio").GetDouble(), 3);
                Assert.Equal(shortGear.Shifts, sRoot.GetProperty("summary").GetProperty("gearShiftCount").GetInt32());
            }

            Assert.Contains("4.35", shortGear.Markdown, StringComparison.Ordinal);
            Assert.Contains("3.05", tallGear.Markdown, StringComparison.Ordinal);

            // Shorter gearing => engine spins faster at a given road speed and shifts earlier/more often.
            Assert.True(shortGear.Shifts >= tallGear.Shifts,
                $"Short gearing shifts {shortGear.Shifts} should be >= tall {tallGear.Shifts}.");
            Assert.True(shortGear.MeanRpm > tallGear.MeanRpm,
                $"Short gearing mean RPM {shortGear.MeanRpm:F0} should exceed tall {tallGear.MeanRpm:F0}.");
            Assert.True(shortGear.PeakRpm >= tallGear.PeakRpm - 1.0,
                $"Short gearing peak RPM {shortGear.PeakRpm:F0} should not be below tall {tallGear.PeakRpm:F0}.");
            // Note: early (2s) launch speed is traction-limited in 1st gear, so it is intentionally not asserted
            // to favour short gearing; both launches must still make real progress.
            Assert.True(shortGear.SpeedAt2s > 25.0 && tallGear.SpeedAt2s > 25.0);
        }

        // ------------------------------------------------------------------------------------------------
        // 5. Anti-roll bars
        // ------------------------------------------------------------------------------------------------
        private sealed record CornerRun(string Json, string Markdown, double PeakYawRate);

        private static CornerRun RunCorner(double frontArb, double rearArb)
        {
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            setup.FrontAntiRollStiffnessNPerM = frontArb;
            setup.RearAntiRollStiffnessNPerM = rearArb;
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive(), setup);
            TelemetryRecorder recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 3);

            for (int i = 0; i < 420; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.65));
                recorder.ObserveStep(sim);
            }
            for (int i = 0; i < 240; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.32, steer: 0.38));
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            return new CornerRun(
                TelemetryJsonExporter.ToJson(bundle),
                TelemetryMarkdownExporter.ToMarkdown(bundle),
                bundle.Summary.PeakAbsYawRateDegPerSec);
        }

        [Fact]
        public void AntiRollBarSetupChange_ExportsExactValuesAndRearStiffSetupYawsHarder()
        {
            CornerRun frontStiff = RunCorner(58000.0, 2000.0);
            CornerRun rearStiff = RunCorner(2000.0, 58000.0);

            JsonElement fRoot = Parse(frontStiff.Json, out JsonDocument fDoc);
            JsonElement rRoot = Parse(rearStiff.Json, out JsonDocument rDoc);
            using (fDoc)
            using (rDoc)
            {
                JsonElement fSetup = fRoot.GetProperty("setup");
                JsonElement rSetup = rRoot.GetProperty("setup");
                Assert.Equal(58000.0, fSetup.GetProperty("frontAntiRollStiffnessNPerM").GetDouble(), 1);
                Assert.Equal(2000.0, fSetup.GetProperty("rearAntiRollStiffnessNPerM").GetDouble(), 1);
                Assert.Equal(2000.0, rSetup.GetProperty("frontAntiRollStiffnessNPerM").GetDouble(), 1);
                Assert.Equal(58000.0, rSetup.GetProperty("rearAntiRollStiffnessNPerM").GetDouble(), 1);
                Assert.Equal(rearStiff.PeakYawRate,
                    rRoot.GetProperty("summary").GetProperty("peakAbsYawRateDegPerSec").GetDouble(), 1);
            }

            Assert.Contains("58000 / 2000 N/m", frontStiff.Markdown, StringComparison.Ordinal);
            Assert.Contains("2000 / 58000 N/m", rearStiff.Markdown, StringComparison.Ordinal);

            Assert.True(rearStiff.PeakYawRate > frontStiff.PeakYawRate,
                $"Rear-stiff ARB peak yaw {rearStiff.PeakYawRate:F2} deg/s should exceed front-stiff {frontStiff.PeakYawRate:F2} deg/s.");
        }

        // ------------------------------------------------------------------------------------------------
        // 6. AI-01 fairness: no internal solver constants in export
        // ------------------------------------------------------------------------------------------------
        [Fact]
        public void ExportedTelemetry_NeverLeaksInternalSolverConstants()
        {
            VehicleSimulation sim = CreateSimulation(PhysicsProfilePresets.CreatePrototypeStreetAction());
            TelemetryRecorder recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 4);
            Settle(sim, recorder);
            for (int i = 0; i < 480; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.9, steer: i > 240 ? 0.4 : 0.0, handbrake: i > 400 ? 1.0 : 0.0));
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            string json = TelemetryJsonExporter.ToJson(bundle);
            string markdown = TelemetryMarkdownExporter.ToMarkdown(bundle);

            using JsonDocument doc = JsonDocument.Parse(json);
            foreach (string forbidden in new[] { "yawStabilityDeadzoneDeg", "baseTireFrictionMu", "tireLoadSensitivity", "yawStabilityAssistGain" })
            {
                Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(forbidden, markdown, StringComparison.OrdinalIgnoreCase);
            }

            JsonElement sample = doc.RootElement.GetProperty("samples")[0];
            Assert.True(sample.TryGetProperty("engineLoadNormalized", out _));
            Assert.True(sample.TryGetProperty("maxTireSlipIntensity", out _));
            Assert.True(sample.TryGetProperty("shiftEventCounter", out _));
            Assert.True(sample.GetProperty("wheels").GetProperty("rearLeft").TryGetProperty("tireSlipIntensity", out _));
            JsonElement summary = doc.RootElement.GetProperty("summary");
            foreach (string key in new[] { "gearShiftCount", "maxGearReached", "peakAbsYawRateDegPerSec", "peakTireSlipIntensity", "highSlipSampleCount", "rearBrakeLockSampleCount", "airborneSampleCount", "wallCollisionEventCount", "peakCollisionImpulseNewtonSec", "finalStructuralDamagePercent" })
                Assert.True(summary.TryGetProperty(key, out _), $"Missing summary key {key}");
        }

        // ------------------------------------------------------------------------------------------------
        // 7. Airborne jump & wall-collision impulse across subsampling
        // ------------------------------------------------------------------------------------------------
        private sealed class JumpAndWallWorldQuery : IWorldCollisionQuery
        {
            public bool Raycast(in Ray3 ray, double maxDistance, out WorldRaycastHit hit)
            {
                // Gap between Z=12 and Z=26 causes full airborne phase
                if (ray.Origin.Z >= 12.0 && ray.Origin.Z < 26.0)
                {
                    hit = WorldRaycastHit.None;
                    return false;
                }
                if (ray.Direction.Y < -1e-4 && ray.Origin.Y >= 0.0)
                {
                    double t = -ray.Origin.Y / ray.Direction.Y;
                    if (t >= 0.0 && t <= maxDistance)
                    {
                        hit = new WorldRaycastHit(true, t, ray.Origin + ray.Direction * t, Vec3.Up, 1.0);
                        return true;
                    }
                }
                hit = WorldRaycastHit.None;
                return false;
            }

            public bool ResolveChassisPenetration(
                in Vec3 center,
                in Quat orientation,
                in Vec3 halfExtents,
                out Vec3 contactPoint,
                out Vec3 pushNormal,
                out double penetrationDepth)
            {
                double frontZ = center.Z + halfExtents.Z;
                if (frontZ > 36.0)
                {
                    contactPoint = new Vec3(center.X, center.Y, 36.0);
                    pushNormal = new Vec3(0.0, 0.0, -1.0);
                    penetrationDepth = frontZ - 36.0;
                    return true;
                }
                contactPoint = center;
                pushNormal = Vec3.Up;
                penetrationDepth = 0.0;
                return false;
            }
        }

        [Fact]
        public void TelemetryRecorder_CapturesAirborneJumpAndWallCollisionAcrossSubsampling()
        {
            var sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new JumpAndWallWorldQuery(),
                new Vec3(0.0, 0.58, -40.0),
                Quat.Identity);

            var recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 6);
            for (int i = 0; i < 600; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 1.0, nitrousPressed: true));
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            Assert.True(bundle.Summary.AirborneSampleCount > 0, "Expected airborne samples over jump gap.");
            Assert.True(bundle.Summary.WallCollisionEventCount >= 1, "Expected discrete wall collision event.");
            Assert.True(bundle.Summary.PeakCollisionImpulseNewtonSec > 1000.0, "Expected peak collision impulse > 1000 N*s.");

            string json = TelemetryJsonExporter.ToJson(bundle);
            string md = TelemetryMarkdownExporter.ToMarkdown(bundle);
            Assert.Contains("wallCollisionEventCount", json, StringComparison.Ordinal);
            Assert.Contains("peakCollisionImpulseNewtonSec", json, StringComparison.Ordinal);
            Assert.Contains("airborneSampleCount", json, StringComparison.Ordinal);
            Assert.Contains("Wall Collision Events / Peak Impulse", md, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------------------------------------
        // 8. ArcadeCarPhysics (MIT) airborne stabilization & AI-01 privacy
        // ------------------------------------------------------------------------------------------------
        [Fact]
        public void ArcadeCarPhysicsPort_StabilizesAirborneTiltAndMaintainsPrivacy()
        {
            Quat tilted = Quat.FromAxisAngle(Vec3.Forward, 25.0 * MathUtil.Deg2Rad)
                        * Quat.FromAxisAngle(Vec3.Right, 18.0 * MathUtil.Deg2Rad);

            var sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 30.0, 0.0),
                tilted);

            var recorder = new TelemetryRecorder(120.0, 6);
            for (int i = 0; i < 90; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.2));
                recorder.ObserveStep(sim);
            }

            VehiclePhysicalState finalState = sim.CurrentState;
            Assert.True(finalState.IsAirborne);
            Assert.False(double.IsNaN(finalState.Orientation.RollDegrees) || double.IsNaN(finalState.Orientation.PitchDegrees));
            Assert.True(System.Math.Abs(finalState.Orientation.RollDegrees) < 10.0,
                $"Expected airborne roll stabilization < 10 deg, got {finalState.Orientation.RollDegrees:F2}");
            Assert.True(System.Math.Abs(finalState.Orientation.PitchDegrees) < 10.0,
                $"Expected airborne pitch stabilization < 10 deg, got {finalState.Orientation.PitchDegrees:F2}");

            string json = TelemetryJsonExporter.ToJson(recorder.BuildBundle(sim));
            Assert.DoesNotContain("arcadeLateralGripBlend", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("flightStabilizationGain", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("handbrakeDriftDecaySeconds", json, StringComparison.OrdinalIgnoreCase);
        }
    }
}
