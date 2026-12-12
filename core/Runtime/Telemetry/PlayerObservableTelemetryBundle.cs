using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Telemetry
{
    public sealed class TelemetrySessionContext
    {
        public string SessionId { get; }
        public string RunId { get; }
        public string Mode { get; }
        public string VehiclePreset { get; }

        public TelemetrySessionContext(
            string sessionId = "local-session",
            string runId = "run-001",
            string mode = "test_track",
            string vehiclePreset = "")
        {
            SessionId = string.IsNullOrWhiteSpace(sessionId) ? "local-session" : sessionId;
            RunId = string.IsNullOrWhiteSpace(runId) ? "run-001" : runId;
            Mode = string.IsNullOrWhiteSpace(mode) ? "test_track" : mode;
            VehiclePreset = vehiclePreset ?? string.Empty;
        }
    }

    public readonly struct ObservableWheelSample
    {
        public readonly bool Grounded;
        public readonly double NormalLoadNewton;
        public readonly double LongitudinalSlipRatio;
        public readonly double LateralSlipAngleDeg;
        public readonly double SurfaceTempCelsius;
        public readonly double WearPercent;
        public readonly double SuspensionCompressionMm;
        public readonly double BrakeTempCelsius;
        public readonly double TireSlipIntensity;
        public readonly bool IsWheelspin;
        public readonly bool IsLocked;

        public ObservableWheelSample(in WheelDynamicState w)
        {
            Grounded = w.IsGrounded;
            NormalLoadNewton = w.NormalLoadNewton;
            LongitudinalSlipRatio = w.LongitudinalSlipRatio;
            LateralSlipAngleDeg = w.LateralSlipAngleRadians * MathUtil.Rad2Deg;
            SurfaceTempCelsius = w.SurfaceTemperatureCelsius;
            WearPercent = w.WearNormalized * 100.0;
            SuspensionCompressionMm = w.CompressionMeters * 1000.0;
            BrakeTempCelsius = w.BrakeTemperatureCelsius;
            TireSlipIntensity = w.TireSlipIntensityNormalized;
            IsWheelspin = w.IsGrounded && w.LongitudinalSlipRatio > 0.22;
            IsLocked = w.IsGrounded && w.LongitudinalSlipRatio < -0.22;
        }
    }

    public readonly struct ObservableTelemetrySample
    {
        public readonly long Tick;
        public readonly long TimestampMs;
        public readonly double TimeSeconds;
        public readonly string ActiveProfileId;
        public readonly double SpeedKph;
        public readonly double LongitudinalG;
        public readonly double LateralG;
        public readonly double YawRateDegPerSec;
        public readonly double PitchDeg;
        public readonly double RollDeg;
        public readonly double HeadingYawDeg;
        public readonly Vec3 PositionMeters;
        public readonly Vec3 ForwardVector;
        public readonly Vec3 VelocityMps;
        public readonly Vec3 AngularVelocityRadPerSec;
        public readonly double BodySlipAngleDeg;
        public readonly double EngineRpm;
        public readonly int Gear;
        public readonly double CoolantTempCelsius;
        public readonly double NitrousRemainingSeconds;
        public readonly bool NitrousActive;
        public readonly double ThrottleInput;
        public readonly double BrakeInput;
        public readonly double SteerInput;
        public readonly double HandbrakeInput;
        public readonly bool DriftActive;
        public readonly double EngineLoadNormalized;
        public readonly double MaxTireSlipIntensity;
        public readonly int ShiftEventCounter;
        public readonly bool Airborne;
        public readonly double CollisionImpulseNewtonSec;
        public readonly bool CollisionFlag;
        public readonly double StructuralDamageNormalized;
        public readonly ObservableWheelSample FrontLeft;
        public readonly ObservableWheelSample FrontRight;
        public readonly ObservableWheelSample RearLeft;
        public readonly ObservableWheelSample RearRight;

        public ObservableTelemetrySample(
            in VehiclePhysicalState state,
            in VehicleInputFrame input,
            string activeProfileId,
            double peakCollisionImpulseWindow = -1.0)
        {
            Tick = state.Tick;
            TimestampMs = (long)System.Math.Round(state.ElapsedSeconds * 1000.0);
            TimeSeconds = state.ElapsedSeconds;
            ActiveProfileId = activeProfileId;
            SpeedKph = state.SpeedKph;
            LongitudinalG = state.LongitudinalG;
            LateralG = state.LateralG;
            YawRateDegPerSec = state.YawRateDegPerSec;
            PitchDeg = state.Orientation.PitchDegrees;
            RollDeg = state.Orientation.RollDegrees;
            HeadingYawDeg = state.Orientation.YawDegrees;
            PositionMeters = state.Position;
            ForwardVector = state.Orientation.Forward;
            VelocityMps = state.LinearVelocity;
            AngularVelocityRadPerSec = state.AngularVelocity;
            BodySlipAngleDeg = state.ForwardSpeedMps > 1.0
                ? System.Math.Atan2(state.LateralSpeedMps, state.ForwardSpeedMps) * MathUtil.Rad2Deg
                : 0.0;
            EngineRpm = state.Powertrain.EngineRpm;
            Gear = state.Powertrain.CurrentGear;
            CoolantTempCelsius = state.Powertrain.CoolantTemperatureCelsius;
            NitrousRemainingSeconds = state.Powertrain.NitrousRemainingSeconds;
            NitrousActive = state.Powertrain.IsNitrousActive;
            ThrottleInput = input.Throttle;
            BrakeInput = input.Brake;
            SteerInput = input.Steer;
            HandbrakeInput = input.Handbrake;
            DriftActive = input.Handbrake > 0.1 || System.Math.Abs(BodySlipAngleDeg) >= 8.0;
            EngineLoadNormalized = state.Powertrain.EngineLoadNormalized;
            MaxTireSlipIntensity = state.MaxTireSlipIntensity;
            ShiftEventCounter = state.Powertrain.ShiftEventCounter;
            Airborne = state.IsAirborne;
            CollisionImpulseNewtonSec = peakCollisionImpulseWindow >= 0.0
                ? peakCollisionImpulseWindow
                : state.LastCollisionImpulseNewtonSec;
            CollisionFlag = CollisionImpulseNewtonSec > 1000.0;
            StructuralDamageNormalized = state.CumulativeStructuralDamageNormalized;
            FrontLeft = new ObservableWheelSample(state.FrontLeft);
            FrontRight = new ObservableWheelSample(state.FrontRight);
            RearLeft = new ObservableWheelSample(state.RearLeft);
            RearRight = new ObservableWheelSample(state.RearRight);
        }
    }

    public sealed class ObservableSetupSnapshot
    {
        public double TotalCurbMassKg { get; }
        public double FrontSpringRateNPerM { get; }
        public double RearSpringRateNPerM { get; }
        public double FrontDamperNSecPerM { get; }
        public double RearDamperNSecPerM { get; }
        public double SuspensionRestLengthMm { get; }
        public double FrontAntiRollStiffnessNPerM { get; }
        public double RearAntiRollStiffnessNPerM { get; }
        public double FrontCamberDeg { get; }
        public double RearCamberDeg { get; }
        public double BrakeBiasFrontPercent { get; }
        public double FinalDriveRatio { get; }
        public double[] ForwardGearRatios { get; }
        public double LsdLockingPercent { get; }

        public ObservableSetupSnapshot(in VehicleSpec spec, in VehicleSetup setup)
        {
            TotalCurbMassKg = spec.BaseMassKg + setup.AdditionalMountedMassKg;
            FrontSpringRateNPerM = setup.FrontSpringRateNPerM;
            RearSpringRateNPerM = setup.RearSpringRateNPerM;
            FrontDamperNSecPerM = setup.FrontDamperNSecPerM;
            RearDamperNSecPerM = setup.RearDamperNSecPerM;
            SuspensionRestLengthMm = setup.SuspensionRestLengthMeters * 1000.0;
            FrontAntiRollStiffnessNPerM = setup.FrontAntiRollStiffnessNPerM;
            RearAntiRollStiffnessNPerM = setup.RearAntiRollStiffnessNPerM;
            FrontCamberDeg = setup.FrontCamberDegrees;
            RearCamberDeg = setup.RearCamberDegrees;
            BrakeBiasFrontPercent = setup.BrakeBiasFront * 100.0;
            FinalDriveRatio = setup.FinalDriveRatio;
            ForwardGearRatios = (double[])setup.ForwardGearRatios.Clone();
            LsdLockingPercent = setup.LsdLockingCoefficient * 100.0;
        }
    }

    public sealed class ObservableSummaryMetrics
    {
        public double PeakSpeedKph { get; set; }
        public double PeakAccelerationG { get; set; }
        public double PeakBrakingDecelerationG { get; set; }
        public double PeakAbsLateralG { get; set; }
        public double PeakEngineRpm { get; set; }
        public double PeakCoolantTempCelsius { get; set; }
        public double PeakTireSurfaceTempCelsius { get; set; }
        public double PeakBrakeTempCelsius { get; set; }
        public double MaxTireWearPercent { get; set; }
        public int RearWheelspinSampleCount { get; set; }
        public int FrontBrakeLockSampleCount { get; set; }
        public int GearShiftCount { get; set; }
        public int MaxGearReached { get; set; }
        public double PeakAbsYawRateDegPerSec { get; set; }
        public double PeakTireSlipIntensity { get; set; }
        public int HighSlipSampleCount { get; set; }
        public int RearBrakeLockSampleCount { get; set; }
        public int AirborneSampleCount { get; set; }
        public int WallCollisionEventCount { get; set; }
        public double PeakCollisionImpulseNewtonSec { get; set; }
        public double FinalStructuralDamagePercent { get; set; }
    }

    /// <summary>
    /// Player-observable telemetry and garage setup bundle exported identically to player tools, external AI, and paid in-game AI (AI-01).
    /// Excludes private physics-solver constants and magic multipliers.
    /// [Prototype / Non-Final Schema — finalized sensor list remains DEFERRED under PHYS-MODEL / AI-01]
    /// </summary>
    public sealed class PlayerObservableTelemetryBundle
    {
        public const string PrototypeSchemaVersion = "0.1.0-mvp1-prototype-deferred";

        public string SchemaVersion { get; }
        public string SessionId { get; }
        public string RunId { get; }
        public string Mode { get; }
        public string VehiclePreset { get; }
        public string VehicleId { get; }
        public string VehicleDisplayName { get; }
        public string FinalPhysicsProfileId { get; }
        public double FixedSimulationRateHz { get; }
        public int SampleIntervalTicks { get; }
        public double TotalElapsedSeconds { get; }
        public double TotalDistanceMeters { get; }
        public ObservableSetupSnapshot Setup { get; }
        public ObservableSummaryMetrics Summary { get; }
        public IReadOnlyList<ObservableTelemetrySample> Samples { get; }

        public PlayerObservableTelemetryBundle(
            string vehicleId,
            string vehicleDisplayName,
            string finalPhysicsProfileId,
            double fixedSimulationRateHz,
            int sampleIntervalTicks,
            double totalElapsedSeconds,
            double totalDistanceMeters,
            ObservableSetupSnapshot setup,
            ObservableSummaryMetrics summary,
            IReadOnlyList<ObservableTelemetrySample> samples,
            string sessionId = "local-session",
            string runId = "run-001",
            string mode = "test_track",
            string vehiclePreset = "")
        {
            SchemaVersion = PrototypeSchemaVersion;
            SessionId = string.IsNullOrWhiteSpace(sessionId) ? "local-session" : sessionId;
            RunId = string.IsNullOrWhiteSpace(runId) ? "run-001" : runId;
            Mode = string.IsNullOrWhiteSpace(mode) ? "test_track" : mode;
            VehiclePreset = string.IsNullOrWhiteSpace(vehiclePreset) ? vehicleId : vehiclePreset;
            VehicleId = vehicleId;
            VehicleDisplayName = vehicleDisplayName;
            FinalPhysicsProfileId = finalPhysicsProfileId;
            FixedSimulationRateHz = fixedSimulationRateHz;
            SampleIntervalTicks = sampleIntervalTicks;
            TotalElapsedSeconds = totalElapsedSeconds;
            TotalDistanceMeters = totalDistanceMeters;
            Setup = setup;
            Summary = summary;
            Samples = samples;
        }
    }
}
